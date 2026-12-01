using System.Globalization;

namespace VRAssemblySDK.Core
{
    /// <summary>
    /// Locale-independent number formatting for reports. "N0" follows the machine's regional settings (en-IN groups
    /// 8546536 as 85,46,536), which made one report print two different groupings for the same number.
    /// </summary>
    public static class NumberFormat
    {
        /// <summary>Thousands-grouped integer, always "8,546,536".</summary>
        public static string N0(double value) => value.ToString("N0", CultureInfo.InvariantCulture);
    }
}
