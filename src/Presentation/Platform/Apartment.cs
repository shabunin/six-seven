namespace Portable;

/// <summary>Only Windows has apartments. Elsewhere each thread is as good as one of its own.</summary>
public static class Apartment
{
    public static ApartmentState Of(Thread thread) => OperatingSystem.IsWindows() ? thread.GetApartmentState() : ApartmentState.STA;

    public static void Set(Thread thread, ApartmentState state)
    {
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(state);
    }
}
