using Knx.Ets.Sdk.Product;

namespace Knx.Ets.Sdk.Project
{
    public sealed partial class ModuleArgument
    {
        // The instance carries the value. The module definition supplies the name, type and allocation.
        internal override DomObject? Defaults => Read("RefId") is { } id && Up<Device>() is { } device
            ? Model.Find(device.FullId(id)) : null;
        public ModuleArgumentType Type => Get("Type", ModuleArgumentType.Numeric);
        public object Value => Type == ModuleArgumentType.Numeric ? Get<long>("Value") : Get<string>("Value");
    }

    // Devices of KNX IoT are not loaded here, and what ETS has done with them the files do not tell.
    public sealed partial class Device
    {
        public IoTOscoreInformation? IoTOscoreInformation => null;
    }

    public sealed partial class GroupAddress
    {
        public IoTOscoreInformation? IoTOscoreInformation => null;
    }
}
