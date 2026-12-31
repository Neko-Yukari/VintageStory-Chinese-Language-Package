using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using System.Text.RegularExpressions;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace VscnLanguagePack;

/// <summary>Display strings outside Vintage Fireworks 0.26.3's client language lookups.</summary>
public sealed class VintageFireworksLocalization : ModSystem
{
    private const string Domain = "vintagefireworks";
    private Harmony? harmony;

    private sealed record Catalog(Dictionary<string, string> Colorants, Dictionary<string, string> Help,
        Dictionary<string, string[]> Messages);

    private static readonly Lazy<Catalog> Strings = new(() =>
    {
        using var stream = typeof(VintageFireworksLocalization).Assembly.GetManifestResourceStream("vintagefireworks.runtime.json")!;
        return JsonSerializer.Deserialize<Catalog>(stream)!;
    });

    public override double ExecuteOrder() => -10000;
    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;

    public override void StartPre(ICoreAPI api)
    {
        if (api.ModLoader.GetMod(Domain)?.Info?.Version != "0.26.3") return;
        var system = api.ModLoader.GetModSystem("VintageFireworks.VintageFireworksModSystem");
        if (system == null) return;

        harmony = new Harmony("vscnlangpack.vintagefireworks");
        try
        {
            ApplyPatches(harmony, system.GetType().Assembly);
        }
        catch (Exception ex)
        {
            Dispose();
            api.Logger.Warning("[VSCN] Vintage Fireworks localization unavailable: {0}", ex);
        }
    }

    public override void Dispose()
    {
        harmony?.UnpatchAll(harmony.Id);
        harmony = null;
    }

    public static void ApplyPatches(Harmony patcher, Assembly assembly)
    {
        var owner = typeof(VintageFireworksLocalization);
        var translator = new HarmonyMethod(owner, nameof(TranslateDisplay));
        void Patch(string typeName, string methodName)
        {
            var type = assembly.GetType("VintageFireworks." + typeName, throwOnError: true)!;
            var method = AccessTools.DeclaredMethod(type, methodName) ?? throw new MissingMethodException(type.FullName, methodName);
            patcher.Patch(method, transpiler: translator);
        }

        Patch("ItemFireworkPowder", "GetHeldItemInfo");
        Patch("BlockEntityMortar", "GetBlockInfo");
        Patch("GuiDialogShowMachine", "UpdateTexts");
        Patch("GuiDialogShowEditor", "SizeName");
        Patch("GuiDialogShowEditor", "InfoText");
        Patch("GuiDialogShowEditor", "DrawTimeline");
        // The editor in 0.26.3 references the 1.22 void overload. Harmony cannot
        // resolve its method body on clients where SetValue returns a boolean.
        var setValue = typeof(GuiElementEditableTextBase).GetMethod("SetValue", [typeof(string), typeof(bool)]);
        if (setValue?.ReturnType == typeof(void)) Patch("GuiDialogShowEditor", "UpdateTexts");
        Patch("FireworkLights", "StartClientSide");
        Patch("FireworkSoundEngine", "StartClientSide");

        // Server commands arrive as preformatted handbook pages and chat replies.
        if (AccessTools.TypeByName("Vintagestory.GameContent.GuiHandbookCommandPage") is { } page &&
            AccessTools.Constructor(page, [typeof(IChatCommand), typeof(string), typeof(string), typeof(bool)]) is { } constructor)
            patcher.Patch(constructor, postfix: new HarmonyMethod(owner, nameof(HandbookHelp)));
        if (AccessTools.TypeByName("Vintagestory.Client.NoObf.HudDialogChat") is { } chat &&
            AccessTools.DeclaredMethod(chat, "OnNewServerToClientChatLine") is { } receive)
            patcher.Patch(receive, prefix: new HarmonyMethod(owner, nameof(ServerReply)));
    }

    private static IEnumerable<CodeInstruction> TranslateDisplay(IEnumerable<CodeInstruction> instructions)
    {
        foreach (var instruction in instructions)
        {
            yield return instruction;
            // CaliberName also populates a shared product cache. Only localize the
            // value at its UI call sites, leaving the definitions in both languages intact.
            if (instruction.operand is MethodInfo { Name: "CaliberName", DeclaringType.Name: "FireworkDefs" })
                yield return CodeInstruction.Call(typeof(VintageFireworksLocalization), nameof(Caliber));
            else if (instruction.opcode == OpCodes.Ldfld && instruction.operand is FieldInfo { Name: "ChemEn", DeclaringType.Name: "FwColor" })
                yield return CodeInstruction.Call(typeof(VintageFireworksLocalization), nameof(Colorant));
            else if (instruction.operand is MethodInfo { Name: "OffsetText", DeclaringType.Name: "BlockEntityShowMachine" })
                yield return CodeInstruction.Call(typeof(VintageFireworksLocalization), nameof(Offset));
            else if (instruction.opcode == OpCodes.Ldstr && instruction.operand is string text &&
                     (text is "s" or " s" or " min" || Strings.Value.Help.ContainsKey(text)))
                yield return CodeInstruction.Call(typeof(VintageFireworksLocalization), nameof(Label));
        }
    }

    private static string Caliber(string text) => Lang.CurrentLocale == "zh-cn"
        ? text.Replace(" inch (", " 英寸（").Replace(" mm)", " 毫米）") : text;

    private static string Colorant(string text) => Lang.CurrentLocale == "zh-cn"
        ? Strings.Value.Colorants.GetValueOrDefault(text, text) : text;

    private static string Offset(string text) => Lang.CurrentLocale == "zh-cn" ? text.Replace(" s", " 秒") : text;

    private static string Label(string text)
    {
        if (Lang.CurrentLocale != "zh-cn") return text;
        return text switch
        {
            "s" => "秒",
            " s" => " 秒",
            " min" => " 分钟",
            _ => Strings.Value.Help.GetValueOrDefault(text, text)
        };
    }

    private static void HandbookHelp(IChatCommand __0, ref string ___TextCacheAll)
    {
        if (Lang.CurrentLocale != "zh-cn" || __0.Name is not ("fwshow" or "fwrange")) return;
        foreach (var (source, translation) in Strings.Value.Help)
            ___TextCacheAll = ___TextCacheAll.Replace(source, translation);
    }

    // Only the mod's original English/German server messages are matched. The
    // captures are passed back to the same language keys used by its local UI.
    private sealed record Response(string Key, string Literal, Regex? Pattern);

    private static readonly Lazy<Response[]> Responses = new(() =>
        Strings.Value.Messages.SelectMany(pair => pair.Value.Select(source =>
        {
            var parts = Regex.Split(source, @"\{\d+\}");
            if (parts.Length == 1) return new Response(pair.Key, source, null);
            // These are the only four values used by the igniter. Avoid matching unrelated timers.
            var capture = pair.Key == "igniter-delay" ? "(0|3|5|10)" : "(.+?)";
            var pattern = @"\A" + string.Join(capture, parts.Select(Regex.Escape)) + @"\z";
            return new Response(pair.Key, parts.MaxBy(s => s.Length)!, new Regex(pattern, RegexOptions.NonBacktracking));
        }))
        // The generic distance + problem template also matches the scheduled start entry.
        .OrderBy(response => response.Key == "fwshow-problem")
        .ToArray());

    private static void ServerReply(ref string __1, EnumChatType __2)
    {
        if (Lang.CurrentLocale != "zh-cn" || string.IsNullOrEmpty(__1) ||
            __2 is not (EnumChatType.Notification or EnumChatType.CommandSuccess or EnumChatType.CommandError)) return;
        if (!__1.Contains('\n'))
        {
            __1 = TranslateLine(__1);
            return;
        }
        var lines = __1.Split('\n');
        for (int i = 0; i < lines.Length; i++) lines[i] = TranslateLine(lines[i]);
        __1 = string.Join('\n', lines);
    }

    private static string TranslateLine(string text, bool nested = false)
    {
        foreach (var (key, literal, pattern) in Responses.Value)
        {
            if (pattern == null ? text != literal : !text.Contains(literal, StringComparison.Ordinal)) continue;
            if (!nested && (key.StartsWith("show-label-", StringComparison.Ordinal) || key == "fwshow-zone-fallback")) continue;
            var match = pattern?.Match(text);
            if (match is { Success: false }) continue;
            string code = Domain + ":" + key;
            if (!Lang.HasTranslation(code, false, false)) return text;
            if (match == null) return Lang.Get(code);
            var args = match.Groups.Cast<Group>().Skip(1).Select(group => group.Value).ToArray();
            if (!nested)
            {
                switch (key)
                {
                    case "show-cue":
                    case "fwshow-problem":
                        args[1] = TranslateLine(args[1], true);
                        break;
                    case "show-arm-warning":
                        args[0] = TranslateLine(args[0], true);
                        break;
                    case "fwshow-entry":
                        args[3] = Offset(args[3]);
                        break;
                    case "fwshow-clock":
                        int start = args[0].IndexOf(" (", StringComparison.Ordinal);
                        if (start >= 0 && args[0].EndsWith(')'))
                            args[0] = args[0][..start] + "（" + TranslateLine(args[0][(start + 2)..^1], true) + "）";
                        break;
                }
            }
            return Lang.Get(code, args);
        }
        return text;
    }
}
