using System.Globalization;
using System.Reflection;
using System.Resources;

namespace Knx.Ets.Common.Types.Exceptions
{
    /// <summary>
    /// The texts of exceptions. An app does not give the text itself, but a class with resources and the name of one of them.
    /// </summary>
    internal static class ExceptionText
    {
        public static string Of(Type? resources, string? name, object?[]? arguments = null) => Format(Find(resources, name ?? "") ?? name ?? "", arguments);
        public static string Of(System.Linq.Expressions.Expression<Func<string>>? text, object?[]? arguments = null) => Format(text?.Compile()() ?? "", arguments);

        private static string Format(string text, object?[]? arguments)
        {
            // A mistake in a text must not hide what it is about.
            try { return arguments is { Length: > 0 } ? string.Format(CultureInfo.CurrentCulture, text, arguments) : text; }
            catch (FormatException) { return text; }
        }

        private static string? Find(Type? resources, string name)
        {
            const BindingFlags Any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            if (resources == null || name.Length == 0) return null;
            try { if (resources.GetProperty(name, Any)?.GetValue(null) is string text) return text; }
            catch (TargetInvocationException) { }
            // Such a class knows where its texts are. One without this has them under its own name.
            var manager = resources.GetProperty("ResourceManager", Any)?.GetValue(null) as ResourceManager ?? new ResourceManager(resources);
            try { return manager.GetString(name, CultureInfo.CurrentUICulture); }
            catch (MissingManifestResourceException) { return null; }
        }
    }

    public abstract partial class ObjectModelException
    {
        internal ObjectModelException() { }
        internal ObjectModelException(string? text, Exception? innerException) : base(text, innerException) => Text = text;
        // An app makes exceptions of its own from it.
        protected ObjectModelException(Type resourceType, string messageResourceName) : this(ExceptionText.Of(resourceType, messageResourceName), (Exception?)null) { }
        protected ObjectModelException(Type resourceType, string messageResourceName, Exception innerException) : this(ExceptionText.Of(resourceType, messageResourceName), innerException) { }
        protected ObjectModelException(Type resourceType, string formatResourceName, params object[] arguments) : this(ExceptionText.Of(resourceType, formatResourceName, arguments), (Exception?)null) { }
        protected ObjectModelException(Exception innerException, Type resourceType, string formatResourceName, params object[] arguments) : this(ExceptionText.Of(resourceType, formatResourceName, arguments), innerException) { }
        /// <summary>What went wrong.</summary>
        internal string? Text { get; init; }
        public override string Message => string.IsNullOrEmpty(Text) ? GetType().Name : Text;
        public string LocalizedMessage => Message;
    }

    public sealed partial class CannotBuildUniqueNameException
    {
        public override string Message => base.Message;
    }

    public partial class SecurityValidationException
    {
        public override string ToString() => base.ToString();
    }

    public partial class SplitAndMergeValidationException
    {
        public override string ToString() => base.ToString();
    }

    public partial class ValidationResultException
    {
        public Enum? Result { get; internal init; }
    }

    public partial class UndoRedoMarkerException
    {
        public Reason ErrorReason { get; internal init; }
        public string LocalizedErrorReasonDescription => Message;
    }

    public sealed partial class ValueOutOfRangeException
    {
        public object? MinValue { get; internal init; }
        public object? MaxValue { get; internal init; }
        public IEnumerable<object> ValidValues { get; internal init; } = [];
    }
}
