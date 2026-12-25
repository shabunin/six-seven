#nullable enable
namespace System;

/// <summary>Framework apps can test for a ClickOnce identity even in a domain without one.</summary>
public sealed class ActivationContext
{
    private ActivationContext(ApplicationIdentity identity) => Identity = identity;
    public ApplicationIdentity Identity { get; }
}
