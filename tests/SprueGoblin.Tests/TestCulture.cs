using System.Globalization;
using System.Runtime.CompilerServices;

namespace SprueGoblin.Tests;

internal static class TestCulture
{
    /// <summary>
    /// The tests check the English texts. On a German system the German resources would answer instead, so the
    /// texts are English for every test thread. Dates and numbers keep following the region.
    /// </summary>
    [ModuleInitializer]
    internal static void UseEnglishTexts()
    {
        var english = CultureInfo.GetCultureInfo("en");
        CultureInfo.DefaultThreadCurrentUICulture = english;
        CultureInfo.CurrentUICulture = english;
    }
}
