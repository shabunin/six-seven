namespace SixSeven.Scripting.Tests;

/// <summary>Where the saved scripts are.</summary>
public sealed class LibraryTests
{
    [Fact]
    public void Scripts_go_where_the_program_was_told()
    {
        var before = AppContext.GetData(ScriptLibrary.FolderSetting);
        var folder = Path.Combine(Path.GetTempPath(), "scripts of a test");
        try
        {
            AppContext.SetData(ScriptLibrary.FolderSetting, folder);
            Assert.Equal(folder, new ScriptLibrary().Folder);
            // One that is given comes first.
            Assert.Equal("other", new ScriptLibrary("other").Folder);
            AppContext.SetData(ScriptLibrary.FolderSetting, null);
            Assert.EndsWith(Path.Combine("SixSeven", "scripts"), new ScriptLibrary().Folder);
        }
        finally { AppContext.SetData(ScriptLibrary.FolderSetting, before); }
    }
}
