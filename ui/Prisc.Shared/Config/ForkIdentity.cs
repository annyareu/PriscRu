namespace Prisc.Config
{
    /// <summary>The independent personal PriscRu portable fork. It must not
    /// operate on an official Prisc or Clowd installation or its settings.</summary>
    public static class ForkIdentity
    {
        public const string AppName = "PriscRu";

        // Kept as a property so the upstream integration code can remain
        // intact and compile, but is never invoked by this portable fork.
        public static bool IsPortable => true;

        public static bool MayUseOfficialIntegration => !IsPortable;
    }
}
