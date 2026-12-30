using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace VscnLanguagePack;

/// <summary>Modular Beds 0.7.0 builds its bed names and some tooltips without language keys.</summary>
public sealed class ModularBedsLocalization : ModSystem
{
    private Harmony? harmony;

    public override double ExecuteOrder() => -10000;
    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;

    public override void StartPre(ICoreAPI api)
    {
        if (api.ModLoader.GetMod("modularbeds")?.Info?.Version != "0.7.0") return;
        var system = api.ModLoader.GetModSystem("ModularBeds.ModularBedsSystem");
        if (system == null) return;

        harmony = new Harmony("vscnlangpack.modularbeds");
        try
        {
            ApplyPatches(harmony, system.GetType().Assembly);
        }
        catch (Exception ex)
        {
            Dispose();
            api.Logger.Warning("[VSCN] Modular Beds localization unavailable: {0}", ex);
        }
    }

    public override void Dispose()
    {
        harmony?.UnpatchAll(harmony.Id);
        harmony = null;
    }

    public static void ApplyPatches(Harmony patcher, Assembly assembly)
    {
        // Only modify completed display strings. Held and placed beds share the name builders.
        var single = assembly.GetType("ModularBeds.BlockModularBed", throwOnError: true)!;
        var wide = assembly.GetType("ModularBeds.BlockDoubleBed", throwOnError: true)!;
        Patch(single, "NameFor", nameof(TranslateName));
        Patch(wide, "Name", nameof(TranslateName));
        Patch(single, "MaterialDescription", nameof(TranslateInfo));
        Patch(wide, "Instructions", nameof(TranslateInfo));
        Patch(single, "GetPlacedBlockInfo", nameof(TranslateInfo));
        Patch(wide, "GetPlacedBlockInfo", nameof(TranslateInfo));

        void Patch(Type type, string name, string postfix)
        {
            var method = AccessTools.DeclaredMethod(type, name);
            if (method?.ReturnType != typeof(string)) throw new MissingMethodException(type.FullName, name);
            patcher.Patch(method, postfix: new HarmonyMethod(typeof(ModularBedsLocalization), postfix));
        }
    }

    private static string? Lookup(string key) =>
        Lang.HasTranslation(key, false, false) ? Lang.GetUnformatted(key) : null;

    private static string? Material(string title) => Lookup("game:material-" + title.ToLowerInvariant());

    // Both sizes use the same word order and separate the mattress, cover, pillow and topper
    // with "with" or "and". Leave an unrecognized name intact, including third-party additions.
    private static readonly Regex BedName = new(
        @"\A(?<loose>Unassembled )?(?<wood>[A-Za-z]+)(?: (?<style>Slatted|Sturdy))?(?<wide> Double)? Bed(?: Frame(?<nailed> \(Nails Added\))?| with (?<bedding>.+))\z");

    private static void TranslateName(ref string __result)
    {
        if (Lang.CurrentLocale != "zh-cn" || string.IsNullOrEmpty(__result)) return;
        if (__result.StartsWith("Double ", StringComparison.Ordinal))
        {
            if (Mattress(__result["Double ".Length..]) is { } mattress) __result = "双人" + mattress;
            return;
        }

        var match = BedName.Match(__result);
        if (!match.Success || Material(match.Groups["wood"].Value) is not { } wood) return;
        string style = match.Groups["style"].Value switch { "Slatted" => "板条", "Sturdy" => "加固", _ => "" };
        string bed = wood + style + (match.Groups["wide"].Success ? "双人床" : "床");
        if (!match.Groups["bedding"].Success)
        {
            string state = match.Groups["loose"].Success ? "（未组装）" :
                match.Groups["nailed"].Success ? "（已装上钉子）" : "";
            __result = bed + "架" + state;
            return;
        }

        var parts = match.Groups["bedding"].Value.Split([" and ", " with "], StringSplitOptions.None);
        for (int i = 0; i < parts.Length; i++)
        {
            if ((i == 0 ? Mattress(parts[i]) : Bedding(parts[i])) is not { } label) return;
            parts[i] = label;
        }
        __result = bed + "（" + string.Join("、", parts) + "）";
    }

    private static string? Mattress(string text) => text switch
    {
        "Hay Mattress" => "干草床垫",
        "Feather Mattress" => Lookup("modularbeds:block-featherroll-feather-head-north"),
        "Spring Mattress" => Lookup("modularbeds:block-springroll-spring-head-north"),
        _ => null
    };

    private static string? Bedding(string text) => text switch
    {
        "Hide Topper" => "毛皮床褥",
        "Quilted Linen Topper" => Lookup("modularbeds:item-linentopper-single"),
        "Hay Pillow" => Lookup("modularbeds:item-pillow-hay"),
        "Feather Pillow" => Lookup("modularbeds:item-pillow-feather"),
        "Hide Pillow" => Lookup("modularbeds:item-pillow-hide"),
        "Black Bear Fur Pillow" => Lookup("modularbeds:item-pillow-bearblack"),
        "Brown Bear Fur Pillow" => Lookup("modularbeds:item-pillow-bearbrown"),
        "Polar Bear Fur Pillow" => Lookup("modularbeds:item-pillow-bearpolar"),
        "Panda Fur Pillow" => Lookup("modularbeds:item-pillow-bearpanda"),
        "Black Bear Hide" => Lookup("game:item-hide-pelt-bear-black-body"),
        "Brown Bear Hide" => Lookup("game:item-hide-pelt-bear-brown-body"),
        "Polar Bear Hide" => Lookup("game:item-hide-pelt-bear-polar-body"),
        "Panda Hide" => Lookup("game:item-hide-pelt-bear-panda-body"),
        _ when text.EndsWith(" Blanket", StringComparison.Ordinal) =>
            Lookup("game:item-hoovedwearables-blanket-" + text[..^" Blanket".Length].Replace(' ', '-').ToLowerInvariant()),
        _ => null
    };

    private static readonly Regex Materials = new(@"\AWood: (?<wood>[A-Za-z]+)(?: \| Nails: (?<metal>[A-Za-z]+))?\z");
    private static readonly Regex Topper = new(@"\A(Hide Topper|Quilted Linen Topper): (\+\d+(?:[.,]\d+)?) hours\z");

    private static void TranslateInfo(ref string __result)
    {
        if (Lang.CurrentLocale != "zh-cn" || string.IsNullOrEmpty(__result)) return;
        if (!__result.Contains('\n'))
        {
            __result = TranslateLine(__result);
            return;
        }
        var lines = __result.Split('\n');
        for (int i = 0; i < lines.Length; i++) lines[i] = TranslateLine(lines[i]);
        __result = string.Join('\n', lines);
    }

    private static string TranslateLine(string line)
    {
        switch (line)
        {
            case "Add two matching nails and strips.": return "请装上两套材质相同的钉子和垫片。";
            case "Hold right-click with a hammer for three seconds.": return "手持锤子，按住右键 3 秒。";
            case "Install a matching double mattress.": return "请铺上配套的双人床垫。";
            case "Each side sleeps independently; Ctrl + right-click to remove bedding.":
                return "两人可各睡一边，互不影响。按住 Ctrl 并右键点击即可取下寝具。";
        }

        var materials = Materials.Match(line);
        if (materials.Success && Material(materials.Groups["wood"].Value) is { } wood)
        {
            var metal = materials.Groups["metal"];
            if (!metal.Success) return "木材：" + wood;
            if (Material(metal.Value) is { } nails) return $"木材：{wood} | 钉子：{nails}";
        }
        var topper = Topper.Match(line);
        if (topper.Success && Bedding(topper.Groups[1].Value) is { } label)
            return $"{label}：{topper.Groups[2].Value} 小时";
        return line;
    }
}
