using Erp.Kernel.Localization;
using Erp.Kernel.Modules;
using Erp.Modules.Platform.Contracts;

namespace Erp.Modules.Platform.Plans;

/// <summary>
/// The text of a refusal of an operator change (<c>problem.platform.&lt;code&gt;</c>) in one language, with modules and limits named
/// the way people read them in that language (Team notes, ملاحظات الفريق; active users, المستخدمون النشطون) instead of their
/// internal ids, and amounts of storage in KB, MB or GB.
/// </summary>
public static class PlatformMessages
{
    public static string Format(StringCatalog strings, ModuleCatalog modules, string code, object[] args, string language) =>
        strings.Get("problem.platform." + code, language, Arguments(strings, modules, code, args, language));

    /// <summary>The arguments as they read in <paramref name="language"/>, for an answer carrying them.</summary>
    public static object[] Arguments(StringCatalog strings, ModuleCatalog modules, string code, object[] args, string language)
    {
        var storage = args.Length > 0 && args[0] is PlanLimit.StorageBytes;
        return [.. args.Select((a, i) => storage && i > 0 && a is long or int ? Bytes(Convert.ToInt64(a, System.Globalization.CultureInfo.InvariantCulture)) : Name(strings, modules, code, a, language))];
    }

    private static object Name(StringCatalog strings, ModuleCatalog modules, string code, object argument, string language)
    {
        if (argument is not string text)
        {
            return argument;
        }
        if (code == "stateAlready" && strings.Contains("problem.platform.state." + text))
        {
            return strings.Get("problem.platform.state." + text, language);
        }
        if (text is PlanLimit.Users or PlanLimit.StorageBytes && strings.Contains("platform.limitName." + text))
        {
            return strings.Get("platform.limitName." + text, language);
        }
        // A module, or a list of modules ("demo, other").
        var parts = text.Split(", ", StringSplitOptions.None);
        if (parts.All(p => modules.FindModule(p) is not null))
        {
            return string.Join(language == Languages.Arabic ? "، " : ", ", parts.Select(p => ModuleName(strings, modules, p, language)));
        }
        return text;
    }

    /// <summary>A module's name in <paramref name="language"/>: a switchable module's own names, a core module's string <c>module.&lt;name&gt;</c>.</summary>
    public static string ModuleName(StringCatalog strings, ModuleCatalog modules, string module, string language)
    {
        var descriptor = modules.FindModule(module);
        if (descriptor?.Module.Switchable == true)
        {
            return language == Languages.Arabic ? descriptor.Module.NameAr : descriptor.Module.NameEn;
        }
        return strings.Contains("module." + module) ? strings.Get("module." + module, language) : module;
    }

    /// <summary>Bytes as a person reads them: 0 bytes, 11 KB, 4.2 MB, 50 GB (binary units, as the limits are set).</summary>
    public static string Bytes(long bytes)
    {
        string[] units = ["bytes", "KB", "MB", "GB", "TB"];
        decimal value = Math.Max(0, bytes);
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} bytes" : $"{Math.Round(value, value < 10 ? 1 : 0, MidpointRounding.AwayFromZero).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} {units[unit]}";
    }
}
