namespace Orrery.App
{
    /// <summary>The one place to change for a release. Raising Number on the main branch publishes it to everyone.</summary>
    public static class Ver
    {
        public const string Number = "1.2.1";
        /// <summary>GitHub project that releases come from, as owner/name. Empty means this copy cannot update itself.</summary>
        public const string Repo = "revolveaka/orrery";
    }
}
