// What the SDK of ETS 4 and ETS 5 had and that of ETS 6 has no more. Apps made for those versions refer to
// it: names and signatures are those of their references, see tools/AppCheck.

namespace Knx.Ets.Common.Types.Enumerations
{
    /// <summary>The kinds of functions of a building. The numbers are those of the master data, FT-0 and so on.</summary>
    public enum FunctionTypes
    {
        Custom = 0,
        SwitchableLight = 1,
        DimmableLight = 2,
        SunProtection = 3,
        HeatingRadiator = 4,
        HeatingFloor = 5,
    }
}

namespace Knx.Ets.Common.Types
{
    /// <summary>The numbers of properties of interface objects, as the KNX standard and the master data give them.</summary>
    public static class InterfaceObjectPropertyIds
    {
        public static byte PID_OBJECT_TYPE => 1;
        public static byte PID_MANUFACTURER_ID => 12;
        public static byte PID_PROGRAM_VERSION => 13;
        public static byte PID_HARDWARE_TYPE => 78;
    }
}
