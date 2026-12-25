// Types of the SDK that are no objects of the tree, but show an element all the same.

using System.Globalization;
using System.Xml.Linq;

namespace Knx.Ets.Sdk
{
    /// <summary>The element behind such an object.</summary>
    internal sealed class Part : DomObject
    {
        public static Part Of(DomObject owner, XElement? e) => owner.Model.Create<Part>(e ?? new XElement("None"), owner);
        public static IEnumerable<Part> Of(DomObject owner, string path) => XmlNames.Select(owner.Xml, path).Select(e => Of(owner, e));
        /// <summary>The only element at the path, or an empty one.</summary>
        public static Part One(DomObject owner, string path) => Of(owner, XmlNames.Select(owner.Xml, path).FirstOrDefault());
    }
}

namespace Knx.Ets.Sdk.Product
{
    public sealed partial class RegistrationInfo
    {
        internal Part Part { get; init; } = null!;
        private T Get<T>(string path, T absent = default!) => Part.Get(path, absent);
    }

    public sealed partial class AddressTable
    {
        internal Part Part { get; init; } = null!;
        private T Get<T>(string path, T absent = default!) => Part.Get(path, absent);
        private T Ref<T>(string path) where T : DomObject => Part.Ref<T>(path);
    }

    public sealed partial class AssociationTable
    {
        internal Part Part { get; init; } = null!;
        private T Get<T>(string path, T absent = default!) => Part.Get(path, absent);
        private T Ref<T>(string path) where T : DomObject => Part.Ref<T>(path);
    }

    public sealed partial class ApplicationOptions
    {
        internal Part Part { get; init; } = null!;
        private T Get<T>(string path, T absent = default!) => Part.Get(path, absent);
    }

    public sealed partial class ApplicationExtension
    {
        internal Part Part { get; init; } = null!;
        private T Get<T>(string path, T absent = default!) => Part.Get(path, absent);
        public BaggageCollection Baggages => Part.Make<BaggageCollection>("Baggages", () => XmlNames.Select(Part.Xml, "Baggage").Select(e => Part.Model.Find((string?)e.Attribute("RefId"))).OfType<DomObject>());
    }

    public sealed partial class ApplicationMessage
    {
        internal Part Part { get; init; } = null!;
        private T Get<T>(string path, T absent = default!) => Part.Get(path, absent);
    }

    public sealed partial class ApplicationProgramSecurityRole
    {
        internal Part Part { get; init; } = null!;
        private T Get<T>(string path, T absent = default!) => Part.Get(path, absent);
        public ApplicationProgram ApplicationProgram => Part.Up<ApplicationProgram>();
    }

    public sealed partial class ApplicationProgramBusInterface
    {
        internal Part Part { get; init; } = null!;
        private T Get<T>(string path, T absent = default!) => Part.Get(path, absent);
        public ApplicationProgram ApplicationProgram => Part.Up<ApplicationProgram>();
    }

    public sealed partial class Argument
    {
        internal Part Part { get; init; } = null!;
        private T Get<T>(string path, T absent = default!) => Part.Get(path, absent);
        public ModuleDef Parent => Part.Up<ModuleDef>();
    }

    public sealed partial class Allocator
    {
        internal Part Part { get; init; } = null!;
        private T Get<T>(string path, T absent = default!) => Part.Get(path, absent);
        public ApplicationProgram Parent => Part.Up<ApplicationProgram>();
        public ModuleDef ParentModuleDef => Part.Up<ModuleDef>();
    }

    public sealed partial class CalculationParameter
    {
        internal Part Part { get; init; } = null!;
        private T Get<T>(string path, T absent = default!) => Part.Get(path, absent);
        private T Ref<T>(string path) where T : DomObject => Part.Ref<T>(path);
        public ParameterCalculation ParameterCalculation => Part.Up<ParameterCalculation>();
    }

    public sealed partial class ValidationParameter
    {
        internal Part Part { get; init; } = null!;
        private T Get<T>(string path, T absent = default!) => Part.Get(path, absent);
        private T Ref<T>(string path) where T : DomObject => Part.Ref<T>(path);
        public ParameterValidation ParameterValidation => Part.Up<ParameterValidation>();
    }

    public sealed partial class ApplicationFixUp
    {
        internal Part Part { get; init; } = null!;
        public ApplicationAbsoluteSegment CodeSegment => Part.Ref<ApplicationAbsoluteSegment>("CodeSegment");
        public MasterData.MaskEntry FunctionReference => Part.Ref<MasterData.MaskEntry>("FunctionRef");
        public IEnumerable<uint> Offsets => XmlNames.Select(Part.Xml, "Offset").Select(e => uint.Parse(e.Value, CultureInfo.InvariantCulture)).ToList();
    }

    public sealed partial class ApplicationParameter
    {
        internal DomObject Of { get; init; } = null!;
        public ParameterCollection Parameters => Of.Items<ParameterCollection>("Static/Parameters/Parameter");
        public ParameterUnionCollection Unions => Of.Items<ParameterUnionCollection>("Static/Parameters/Union");
    }
}
