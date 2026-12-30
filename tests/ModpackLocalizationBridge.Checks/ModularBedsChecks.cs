using System.Reflection;
using System.Text;
using System.Text.Json;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using VscnLanguagePack;

internal static class ModularBedsChecks
{
    public static Dictionary<string, string> Translations(string root)
    {
        using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "config/packer/default.json")));
        var version = config.RootElement.GetProperty("gameTranslation").GetProperty("targetVersion").GetString()!;
        var zh = Read($"projects/game/{version}/assets/game/lang/zh-cn.json");
        foreach (var (key, value) in Read("projects/assets/modularbeds/0.7.0/modularbeds/lang/zh-cn.json"))
            zh[key.Contains(':') ? key : "modularbeds:" + key] = value;
        return zh;

        Dictionary<string, string> Read(string path) =>
            JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(root, path)))!;
    }

    public static void Run(Assembly assembly, IEnumerable<string> keys)
    {
        var patcher = new Harmony("vscnlangpack.modularbeds.check");
        ModularBedsLocalization.ApplyPatches(patcher, assembly);
        var single = (Block)Activator.CreateInstance(assembly.GetType("ModularBeds.BlockModularBed", true)!)!;
        var wide = (Block)Activator.CreateInstance(assembly.GetType("ModularBeds.BlockDoubleBed", true)!)!;

        ItemStack Bed(string family, string state, string blanket = "azure-embroidered", string wood = "oak",
            string metal = "iron", string topper = "linen")
        {
            var block = family.StartsWith("double", StringComparison.Ordinal) ? wide : single;
            string lane = block == wide ? "-left" : "";
            block.Code = new AssetLocation("modularbeds", $"{family}-{state}{lane}-head-north");
            block.VariantStrict["state"] = state;
            var stack = new ItemStack(block);
            var types = stack.Attributes.GetOrAddTreeAttribute("types");
            types.SetString("wood", wood);
            types.SetString("metal", metal);
            types.SetString("blanket", blanket);
            types.SetString("topper", topper);
            return stack;
        }

        static string Tooltip(ItemStack stack)
        {
            var text = new StringBuilder();
            stack.Block.GetHeldItemInfo(new DummySlot(stack), text, null!, false);
            return text.ToString().TrimEnd();
        }

        Equal(Bed("slattedbed", "unassembled").GetName(), "橡木板条床架（未组装）");
        Equal(Bed("doublesturdybed", "nailed").GetName(), "橡木加固双人床架（已装上钉子）");
        Equal(Bed("doublemattress", "feather").GetName(), "双人羽毛床垫");
        Equal(Bed("bed", "springcoverpillowbearpanda").GetName(), "橡木床（弹簧床垫、蔚蓝刺绣鞍毯、熊猫毛皮枕、绗缝亚麻床褥）");
        Equal(Bed("doublebed", "hayfurcoverpillowfeather", "bearpolar", topper: "pelt").GetName(),
            "橡木双人床（干草床垫、北极熊毛皮、羽毛枕、毛皮床褥）");
        Equal(Tooltip(Bed("doublebed", "bare")), "请铺上配套的双人床垫。");
        Equal(Tooltip(Bed("doublebed", "nailed")), "手持锤子，按住右键 3 秒。");
        Equal(Tooltip(Bed("doublebed", "unassembled")), "请装上两套材质相同的钉子和垫片。");

        // Rotation, bed end and side do not affect the name. Single rolls use vanilla lookup.
        var states = keys.Where(key => key.StartsWith("modularbeds:block-", StringComparison.Ordinal))
            .Select(key => key.Split('-'))
            .Where(parts => parts[1] is not ("featherroll" or "springroll"))
            .Select(parts => (family: parts[1], state: parts[2])).Distinct().ToArray();
        foreach (var (family, state) in states) Chinese(Bed(family, state).GetName());

        var components = assembly.GetType("ModularBeds.BedComponents", true)!;
        string[] Codes(string name) => (string[])components.GetField(name)!.GetValue(null)!;
        foreach (var style in Codes("BlanketStyles").Concat(Codes("BearStyles")))
        foreach (var pillow in Codes("PillowKinds"))
        {
            var stack = Bed("bed", "feathercoverpillow" + pillow, style);
            Chinese(stack.GetName());
            Equal(stack.Attributes.GetTreeAttribute("types").GetString("blanket"), style);
        }
        foreach (var wood in Codes("Woods"))
        foreach (var metal in Codes("Metals"))
            Chinese(Tooltip(Bed("bed", "nailed", wood: wood, metal: metal)));

        // Placed tooltips also contain vanilla lines and locale-dependent decimal separators.
        var translate = AccessTools.Method(typeof(ModularBedsLocalization), "TranslateInfo");
        object[] lines = ["睡眠\nEach side sleeps independently; Ctrl + right-click to remove bedding.\nHide Topper: +0,75 hours\nWood: Oak | Nails: Iron"];
        translate.Invoke(null, lines);
        Equal((string)lines[0], "睡眠\n两人可各睡一边，互不影响。按住 Ctrl 并右键点击即可取下寝具。\n毛皮床褥：+0,75 小时\n木材：橡木 | 钉子：铁");
        Lang.ChangeLanguage("en");
        Equal(Bed("slattedbed", "unassembled").GetName(), "Unassembled Oak Slatted Bed Frame");
        Equal(Tooltip(Bed("doublebed", "bare")), "Install a matching double mattress.");
        patcher.UnpatchAll(patcher.Id);
        Console.WriteLine($"PASS: {states.Length} Modular Beds states, materials, bedding, assembly, tooltips, attributes and locale fallback.");
    }

    private static void Equal(string actual, string expected)
    {
        if (actual != expected) throw new Exception($"Expected '{expected}', got '{actual}'");
    }

    private static void Chinese(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Any(char.IsAsciiLetter)) throw new Exception("Untranslated: " + text);
    }
}
