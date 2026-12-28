namespace AN225
{
    /// <summary>Mass limits as the displays know them, kg. Flight.cs (DryKg, MaxKg) and Fit.cs (PayloadKg) must say the same;
    /// Source/QA/check_pages.py compares them. No Unity type here: the page test compiles this file alone.</summary>
    internal static class Placard
    {
        internal const float EmptyKg=285000f, MaxKg=640000f, PayloadKg=250000f;
    }
}
