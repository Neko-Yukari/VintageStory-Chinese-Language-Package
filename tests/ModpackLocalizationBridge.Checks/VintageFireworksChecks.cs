using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using VscnLanguagePack;

internal static class VintageFireworksChecks
{
    public static void Run(Assembly mod)
    {
        var survival = Assembly.Load("VSSurvivalMod");
        var game = Assembly.Load("VintagestoryLib");
        var patcher = new Harmony("vscnlangpack.vintagefireworks.check");
        VintageFireworksLocalization.ApplyPatches(patcher, mod);
        Type TypeOf(string type) => mod.GetType("VintageFireworks." + type, true)!;
        var bridge = typeof(VintageFireworksLocalization);
        using var stream = bridge.Assembly.GetManifestResourceStream("vintagefireworks.runtime.json")!;
        using var catalog = JsonDocument.Parse(stream);
        var colorants = catalog.RootElement.GetProperty("Colorants");
        Equal(Lang.Get("game:tabname-vintagefireworks"), "烟花");
        Equal(Lang.Get("vintagefireworks:fwproduct-kugelbombe-100"), "4 英寸（100 毫米）球形礼花弹");
        var cue = Activator.CreateInstance(TypeOf("CustomCue"));
        var editorType = TypeOf("GuiDialogShowEditor");
        var size = AccessTools.DeclaredMethod(editorType, "SizeName");
        Equal(size.Invoke(null, [cue]), "4 英寸（100 毫米）");
        Equal(TypeOf("FireworkDefs").GetMethod("CaliberName")!.Invoke(null, [100, false]), "4 inch (100 mm)");
        var editor = RuntimeHelpers.GetUninitializedObject(editorType);
        AccessTools.Field(editorType, "be").SetValue(editor, Activator.CreateInstance(TypeOf("BlockEntityShowMachine")));
        AccessTools.Field(editorType, "viewSpan").SetValue(editor, 30f);
        Equal(AccessTools.DeclaredMethod(editorType, "InfoText").Invoke(editor, null), "0 发 · 总时长 0:00 · 可见范围 0–30 秒");

        // The base tooltip requires a loaded world. Exercise the mod's own implementation in isolation.
        patcher.Patch(AccessTools.DeclaredMethod(typeof(Item), nameof(Item.GetHeldItemInfo)),
            prefix: new HarmonyMethod(typeof(VintageFireworksChecks), nameof(SkipBaseTooltip)));
        var powder = (Item)Activator.CreateInstance(TypeOf("ItemFireworkPowder"))!;
        var colors = (Array)TypeOf("FireworkDefs").GetField("Colors")!.GetValue(null)!;
        foreach (var color in colors)
        {
            string Field(string name) => (string)color.GetType().GetField(name)!.GetValue(color)!;
            powder.VariantStrict["color"] = Field("Code");
            var tooltip = new StringBuilder();
            powder.GetHeldItemInfo(new DummySlot(new ItemStack(powder)), tooltip, null!, false);
            Equal(tooltip.ToString().Split('\n')[0].TrimEnd(), "发色材料：" + colorants.GetProperty(Field("ChemEn")).GetString());
        }

        var syntax = survival.GetType("Vintagestory.GameContent.ChatCommandSyntax", true)!;
        var page = survival.GetType("Vintagestory.GameContent.GuiHandbookCommandPage", true)!;
        var command = (IChatCommand)Activator.CreateInstance(syntax)!;
        syntax.GetProperty("Name")!.SetValue(command, "fwshow");
        var help = catalog.RootElement.GetProperty("Help").EnumerateObject().ToArray();
        syntax.GetField("FullSyntax")!.SetValue(command, string.Join('\n', help.Select(p => p.Name)));
        var entry = Activator.CreateInstance(page, command, "/fwshow", "server", false);
        Equal(page.GetField("TextCacheAll")!.GetValue(entry), string.Join('\n', help.Select(p => p.Value.GetString())));

        var chat = game.GetType("Vintagestory.Client.NoObf.HudDialogChat", true)!;
        var receive = AccessTools.DeclaredMethod(chat, "OnNewServerToClientChatLine");
        if (Harmony.GetPatchInfo(receive)?.Owners.Contains(patcher.Id) != true) throw new Exception("Missing chat hook");
        var reply = AccessTools.DeclaredMethod(bridge, "ServerReply");
        string Reply(string text, EnumChatType type = EnumChatType.Notification)
        {
            object?[] parameters = [text, type];
            reply.Invoke(null, parameters);
            return (string)parameters[0]!;
        }
        const string test = "Sound test #3: Spherical shell 4 inch (100 mm)";
        Equal(Reply(test), "音效测试 #3：4 英寸（100 毫米）球形礼花弹");
        Equal(Reply("Klangtest #3: Kleine Rakete"), "音效测试 #3：小型火箭烟花");
        Equal(Reply("Pyro-Orchestrion: starting in one minute, but: Pyro-Orchestrion: magazine empty."),
            "距开场还有一分钟。烟花编排机：弹仓空了。");
        Equal(Reply("Show clock: 23:59:30 (Europe/Berlin)\nPyro-Orchestrion 5 blocks away: starts 00:00:02 (in 0:32, offset +2 s)",
            EnumChatType.CommandSuccess), "烟花秀时钟：23:59:30（Europe/Berlin）\n距此 5 格的烟花编排机将于 00:00:02 开场（还剩 0:32，时间偏移 +2 秒）");
        Equal(Reply(test, EnumChatType.OthersMessage), test);
        Equal(Reply("Small rocket"), "Small rocket");
        Equal(Reply("Delay: 7 s"), "Delay: 7 s");
        Equal(Reply("Verzögerung: 10 s"), "延时：10 秒");
        Equal(Reply("Pyro-Orchestrion 5 blocks away: Pyro-Orchestrion: the show is already running."),
            "距此 5 格的烟花编排机：烟花秀已经开始了。");
        var translate = AccessTools.DeclaredMethod(bridge, "TranslateLine");
        string[] args = ["3", "4", "5", "6"];
        foreach (var message in catalog.RootElement.GetProperty("Messages").EnumerateObject())
        {
            foreach (var template in message.Value.EnumerateArray())
            {
                var text = string.Format(template.GetString()!, args);
                Equal(translate.Invoke(null, [text, true]), Lang.Get("vintagefireworks:" + message.Name, args));
            }
        }
        Lang.ChangeLanguage("en");
        Equal(size.Invoke(null, [cue]), "4 inch (100 mm)");
        Equal(Reply(test), test);
        patcher.UnpatchAll(patcher.Id);
        Console.WriteLine($"PASS: Vintage Fireworks, {colors.Length} powder tooltips, shell size, command help, server messages and English fallback.");
    }

    private static bool SkipBaseTooltip() => false;

    private static void Equal(object? actual, string expected)
    {
        if (!Equals(expected, actual)) throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
    }
}
