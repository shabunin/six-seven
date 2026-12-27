using System.Globalization;

namespace SixSeven.Virtual.Tests;

/// <summary>Values as people read and type them.</summary>
public sealed class DataTypeTests
{
    private static readonly CultureInfo Before = CultureInfo.CurrentCulture;

    /// <summary>Does something with the numbers of a country.</summary>
    private static T In<T>(string country, Func<T> work)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(country);
        try { return work(); } finally { CultureInfo.CurrentCulture = Before; }
    }

    [Theory]
    [InlineData(1, 1, "00", "Off")]
    [InlineData(1, 0, "01", "On")]
    [InlineData(1, 8, "00", "Up")]
    [InlineData(1, 8, "01", "Down")]
    [InlineData(1, 7, "01", "Step down")]
    [InlineData(2, 1, "03", "3")]
    [InlineData(3, 7, "09", "Brighter")]
    [InlineData(3, 7, "03", "Darker 25 %")]
    [InlineData(3, 7, "08", "Stop")]
    [InlineData(3, 8, "01", "Up")]
    [InlineData(5, 1, "80", "50 %")]
    [InlineData(5, 3, "FF", "360°")]
    [InlineData(5, 10, "80", "128")]
    [InlineData(6, 10, "FF", "-1")]
    [InlineData(7, 1, "0102", "258")]
    [InlineData(8, 1, "FFFE", "-2")]
    [InlineData(9, 1, "0C33", "21.5 °C")]
    [InlineData(9, 7, "1482", "46.16 %")]
    [InlineData(10, 1, "2F1E05", "Mon 15:30:05")]
    [InlineData(10, 1, "0F1E05", "15:30:05")]
    [InlineData(11, 1, "1B0C1A", "2026-12-27")]
    [InlineData(11, 1, "1F0C5A", "1990-12-31")]
    [InlineData(12, 1, "FFFFFFFF", "4294967295")]
    [InlineData(13, 10, "FFFFFFFF", "-1 Wh")]
    [InlineData(14, 56, "44BB8000", "1500 W")]
    [InlineData(16, 1, "4B4E5800000000000000000000", "KNX")]
    [InlineData(17, 1, "04", "Scene 5")]
    [InlineData(18, 1, "84", "Learn scene 5")]
    [InlineData(0, 0, "0A", "10")]
    [InlineData(0, 0, "0A0B0C", "0A 0B 0C")]
    public void A_value_is_shown_as_its_type_has_it(int main, int sub, string value, string expected) =>
        Assert.Equal(expected, In("", () => new DataType(main, sub).Show(Convert.FromHexString(main == 16 ? value + "00" : value))));

    [Theory]
    [InlineData(1, 1, 1, "on", "01")]
    [InlineData(1, 8, 1, "Down", "01")]
    [InlineData(1, 8, 1, "0", "00")]
    [InlineData(1, 1, 1, "yes", null)]
    [InlineData(5, 1, 1, "50", "80")]
    [InlineData(5, 1, 1, "30", "4D")]
    [InlineData(5, 1, 1, "100 %", "FF")]
    [InlineData(5, 1, 1, "101", null)]
    [InlineData(5, 3, 1, "360°", "FF")]
    [InlineData(6, 10, 1, "-5", "FB")]
    [InlineData(7, 1, 2, "70000", null)]
    [InlineData(8, 1, 2, "−2", "FFFE")]
    [InlineData(9, 1, 2, "21.5 °C", "0C33")]
    [InlineData(9, 1, 2, "21,5", "0C33")]
    [InlineData(9, 1, 2, "", null)]
    [InlineData(9, 1, 2, "700000", null)]
    [InlineData(10, 1, 3, "15:30", "0F1E00")]
    [InlineData(10, 1, 3, "25:00", null)]
    [InlineData(11, 1, 3, "2026-12-27", "1B0C1A")]
    [InlineData(12, 1, 4, "4294967295", "FFFFFFFF")]
    [InlineData(14, 56, 4, "1500", "44BB8000")]
    [InlineData(17, 1, 1, "5", "04")]
    [InlineData(17, 1, 1, "65", null)]
    [InlineData(0, 0, 3, "0A 0B 0C", "0A0B0C")]
    [InlineData(0, 0, 3, "0A 0B", null)]
    public void What_somebody_types_becomes_a_value(int main, int sub, int size, string text, string? expected) =>
        Assert.Equal(expected, In("", () => new DataType(main, sub).Read(text, size)) is { } v ? Convert.ToHexString(v) : null);

    [Fact]
    public void Text_has_as_many_characters_as_there_is_room_for()
    {
        Assert.Equal("4B4E58" + new string('0', 22), Convert.ToHexString(new DataType(16, 1).Read("KNX", 14)!));
        Assert.Null(new DataType(16, 1).Read("fifteen letters", 14));
    }

    [Fact]
    public void Numbers_have_the_point_of_the_country()
    {
        Assert.Equal("21,5 °C", In("de-DE", () => new DataType(9, 1).Show([0x0C, 0x33])));
        Assert.Equal([0x0C, 0x33], In("de-DE", () => new DataType(9, 1).Read("21,5 °C", 2)));
    }

    [Fact]
    public void A_value_that_is_shown_can_be_typed_again()
    {
        foreach (var (type, size) in new[] { (new DataType(5, 1), 1), (new(5, 3), 1), (new(9, 1), 2), (new(9, 4), 2), (new(7, 13), 2), (new(17, 1), 1), (new(1, 9), 1) })
            foreach (var n in new[] { 0, 1, 17, 50 })
                if (type.OfNumber(n, size) is { } v)
                    Assert.Equal(type.Show(v), type.Show(type.Read(type.Main == 17 ? $"{n}" : type.Show(v), size)!));
    }
}
