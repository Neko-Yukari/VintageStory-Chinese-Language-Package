using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using System.Text.RegularExpressions;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace VscnLanguagePack;

/// <summary>Localizes AstraTerra 0.16.1 text that bypasses the game's language service.</summary>
public sealed class AstraTerraLocalization : ModSystem
{
    private Harmony? harmony;

    private sealed record Catalog(
        Dictionary<string, string> Ui,
        Dictionary<string, string> Names,
        Dictionary<string, string> Books,
        Dictionary<string, string> Text,
        Dictionary<string, string> Server,
        Dictionary<string, string> Terms);

    private static readonly Lazy<Catalog> Strings = new(() =>
    {
        using var stream = typeof(AstraTerraLocalization).Assembly.GetManifestResourceStream("astraterra.runtime.json")!;
        return JsonSerializer.Deserialize<Catalog>(stream)!;
    });

    private static bool Chinese => Lang.CurrentLocale == "zh-cn";
    public override double ExecuteOrder() => -10000;
    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;

    public override void StartPre(ICoreAPI api)
    {
        if (api.ModLoader.GetMod("astraterra")?.Info?.Version != "0.16.1") return;
        var system = api.ModLoader.GetModSystem("AstraTerra.AstraTerraModSystem");
        if (system == null) return;

        harmony = new Harmony("vscnlangpack.astraterra");
        try
        {
            ApplyPatches(harmony, system.GetType().Assembly);
        }
        catch (Exception ex)
        {
            Dispose();
            api.Logger.Warning("[VSCN] AstraTerra localization unavailable: {0}", ex);
        }
    }

    public override void Dispose()
    {
        harmony?.UnpatchAll(harmony.Id);
        harmony = null;
    }

    public static void ApplyPatches(Harmony patcher, Assembly assembly)
    {
        var owner = typeof(AstraTerraLocalization);
        var translator = new HarmonyMethod(owner, nameof(TranslateInstructions));
        void PatchUi(string typeName, params string[] methods)
        {
            var type = assembly.GetType("AstraTerra." + typeName, throwOnError: true)!;
            foreach (var name in methods)
            {
                var method = AccessTools.DeclaredMethod(type, name) ?? throw new MissingMethodException(type.FullName, name);
                patcher.Patch(method, transpiler: translator);
            }
        }

        // Only these display methods use the literals as labels. For instance, "on" and "off"
        // are also command arguments, and the server tests for the English prefix "Built ".
        PatchUi("AstraTerraModSystem", "AssetsLoaded", "ToggleStarPlate");
        // This build of AstraTerra calls bool SetValue(string, bool). Older game builds
        // return void, so Harmony cannot read either dialog's IL on those clients.
        var setValue = typeof(GuiElementEditableTextBase).GetMethod("SetValue", [typeof(string), typeof(bool)]);
        if (setValue?.ReturnType == typeof(bool))
        {
            PatchUi("Client.Hud.ConstellationNameDialog", "Compose");
            PatchUi("Client.Hud.PlanetNameDialog", "Compose");
        }
        PatchUi("Client.Observation.TelescopeObservationState", "ModeLabel", "ModeHint");
        PatchUi("Client.Rendering.TelescopeScopeRenderer", "TitleText");
        PatchUi("Client.Rendering.ConstellationOverlayRenderer", "OnMouseDown", "FormatMode");
        PatchUi("Client.Rendering.SextantReadingRenderer", "OnMouseDown", "FormatShade", "FormatGridMode", "ResolveTarget");
        PatchUi("Client.Rendering.SextantViewRenderer", "HintText");
        PatchUi("Client.Rendering.SkyDiscRenderer", "OnRenderFrame", "DescribeNextTurn");
        PatchUi("Client.Rendering.AstrolabePlannerRenderer", "RenderPlanner", "RenderCalibration", "FormatSkyClock",
            "FormatTargetName", "FormatAwayComet", "FormatReturn", "FormatReading", "FormatTransit", "FormatForecastOffset");
        PatchUi("Astronomy.AstrolabeService", "CompassPoint");
        PatchUi("Observation.AstrolabeCalibrationPolicy", "DescribeObstacle", "FormatLatitude", "DescribePlate");
        PatchUi("Observation.SolarBandReading", "Describe");
        PatchUi("Observation.SolarTurnForecast", "SolsticeName");
        PatchUi("Client.Calendar.VanillaCalendarHooks", "Redact");
        PatchUi("Client.Rendering.StarPlatePages", "Captions");
        PatchUi("Client.Rendering.StarPlatePainter", "PaintFigure");
        PatchUi("Constellations.ConstellationBookClient", "CanMutate", "SendMutation", "OnResponse");
        PatchUi("Commands.StarsClientCommands", "Register");

        var commands = assembly.GetType("AstraTerra.Commands.StarsClientCommands", throwOnError: true)!;
        foreach (var name in new[] { "Sightings", "Classify", "Comets", "List", "Info", "Name", "Credit", "Delete",
            "Select", "Connect", "Build", "Debug", "SetDaylightStars", "SetStarfieldMode", "SetSolarSystemArt",
            "SetMoonArt", "SetSkyGridMode", "SetCalendarDisplay", "FrameCost", "SetRenderPath" })
        {
            patcher.Patch(AccessTools.DeclaredMethod(commands, name), postfix: new HarmonyMethod(owner, nameof(CommandResult)));
        }

        var painter = assembly.GetType("AstraTerra.Client.Rendering.StarPlatePainter", throwOnError: true)!;
        var pages = assembly.GetType("AstraTerra.Client.Rendering.StarPlatePages", throwOnError: true)!;
        var disc = assembly.GetType("AstraTerra.Observation.SkyDiscReadingState", throwOnError: true)!;
        patcher.Patch(AccessTools.DeclaredMethod(painter, "PaintTitle"), prefix: new HarmonyMethod(owner, nameof(PlateTitle)));
        patcher.Patch(AccessTools.DeclaredMethod(painter, "PaintCentredLines"), prefix: new HarmonyMethod(owner, nameof(EmptyPlate)));
        patcher.Patch(AccessTools.DeclaredMethod(pages, "Count"), postfix: new HarmonyMethod(owner, nameof(PlateCount)));
        patcher.Patch(AccessTools.DeclaredMethod(disc, "ReportMark"), prefix: new HarmonyMethod(owner, nameof(DiscMessage)));

        // Vanilla books contain server-generated English pages, including in existing saves.
        if (AccessTools.TypeByName("Vintagestory.GameContent.ItemBook") is { } book)
            patcher.Patch(AccessTools.DeclaredMethod(book, "GetHeldItemName"), postfix: new HarmonyMethod(owner, nameof(BookTitle)));
        if (AccessTools.TypeByName("Vintagestory.GameContent.GuiDialogReadonlyBook") is { } dialog)
        {
            var constructor = dialog.GetConstructors().Single(c => c.GetParameters().FirstOrDefault()?.ParameterType == typeof(ItemStack));
            patcher.Patch(constructor, prefix: new HarmonyMethod(owner, nameof(BookPages)));
        }
        if (AccessTools.TypeByName("Vintagestory.Client.NoObf.HudDialogChat") is { } chat &&
            AccessTools.DeclaredMethod(chat, "OnNewServerToClientChatLine") is { } receive)
            patcher.Patch(receive, prefix: new HarmonyMethod(owner, nameof(ServerCommand)));
    }

    private static IEnumerable<CodeInstruction> TranslateInstructions(IEnumerable<CodeInstruction> instructions)
    {
        foreach (var instruction in instructions)
        {
            yield return instruction;
            if (instruction.opcode == OpCodes.Ldstr && instruction.operand is string label && Strings.Value.Ui.ContainsKey(label))
                yield return CodeInstruction.Call(typeof(AstraTerraLocalization), nameof(Label));
            else if (instruction.opcode == OpCodes.Ldfld && instruction.operand is FieldInfo { Name: "Message", DeclaringType.Name: "ConstellationBookResponsePacket" })
                yield return CodeInstruction.Call(typeof(AstraTerraLocalization), nameof(TranslateMessage));
            else if (instruction.operand is MethodInfo { Name: "get_DisplayName" or "DisplayName", ReturnType: var result } && result == typeof(string))
                yield return CodeInstruction.Call(typeof(AstraTerraLocalization), nameof(BodyName));
            else if (instruction.operand is MethodInfo { Name: "get_Provenance", DeclaringType.Name: "AstrolabeTarget" })
                yield return CodeInstruction.Call(typeof(AstraTerraLocalization), nameof(Provenance));
        }
    }

    private static string Label(string text) => Chinese ? Strings.Value.Ui.GetValueOrDefault(text, text) : text;
    private static string Term(string key) => Strings.Value.Terms.GetValueOrDefault(key, key);

    private static string BodyName(string name)
    {
        if (!Chinese || string.IsNullOrEmpty(name)) return name;
        if (Strings.Value.Names.TryGetValue(name, out var translated)) return translated;
        const string hip = "Star HIP ";
        const string suffix = " · comet";
        if (name.StartsWith(hip, StringComparison.Ordinal) && int.TryParse(name.AsSpan(hip.Length), out _))
            return "恒星 HIP " + name[hip.Length..];
        if (name.StartsWith("Unnamed Constellation (#", StringComparison.Ordinal))
            return name.Replace("Unnamed Constellation", "未命名星座");
        if (name.EndsWith(suffix, StringComparison.Ordinal) && Strings.Value.Names.TryGetValue(name[..^suffix.Length], out var comet))
            return comet + "彗星";
        return name;
    }

    private static string Provenance(string text)
    {
        if (!Chinese || string.IsNullOrEmpty(text)) return text;
        if (Strings.Value.Text.TryGetValue(text, out var translation)) return translation;
        if (text.StartsWith("drawn from ", StringComparison.Ordinal)) return text.Replace("drawn from ", "由 ").Replace(" stars", " 颗恒星连成");
        return text.Replace("from ", "观测 ").Replace(" sightings", " 次").Replace(" sighting", " 次")
            .Replace(" over ", "，历时 ").Replace(" days, to ", " 天，精度 ").Replace(", to ", "，精度 ");
    }

    private static void PlateTitle(ref string title) => title = BodyName(title);

    private static void EmptyPlate(ref IReadOnlyList<string> lines)
    {
        if (Chinese) lines = lines.Select(line => Strings.Value.Text.GetValueOrDefault(line, line)).ToArray();
    }

    private static void PlateCount(int amount, string noun, ref string __result)
    {
        if (Chinese) __result = amount + (noun == "star" ? " 颗恒星" : " 条连线");
    }

    private static void DiscMessage(ref string message)
    {
        if (!Chinese || string.IsNullOrEmpty(message)) return;
        if (Strings.Value.Text.TryGetValue(message, out var translation)) message = translation;
        else if (message.StartsWith("The sun crosses at ", StringComparison.Ordinal))
            message = message.Replace("The sun crosses at ", "太阳穿过地平线的方位为 ").Replace(" — hold the disc up to scratch it.", "，持续举盘即可刻下印记。");
        else if (message.StartsWith("Scratched at ", StringComparison.Ordinal))
            message = message.Replace("Scratched at ", "已刻在 ").Replace("°.", "° 处。");
    }

    private static bool IsJournal(ItemStack? stack) => Chinese && stack?.Attributes?.HasAttribute("astraterraBookId") == true;

    private static void BookTitle(ItemStack __0, ref string __result)
    {
        if (IsJournal(__0)) __result = Strings.Value.Books.GetValueOrDefault(__result, __result);
    }

    private static void BookPages(ref ItemStack __0)
    {
        if (!IsJournal(__0)) return;
        // Translate before pagination, on a private copy for the read-only dialog.
        var copy = __0.Clone();
        string title = copy.Attributes.GetString("title") ?? "";
        copy.Attributes.SetString("title", Strings.Value.Books.GetValueOrDefault(title, title));
        copy.Attributes.SetString("text", TranslateLines(copy.Attributes.GetString("text") ?? ""));
        __0 = copy;
    }

    private static void CommandResult(MethodBase __originalMethod, ref string __result)
    {
        if (!Chinese || string.IsNullOrEmpty(__result)) return;
        __result = __originalMethod.Name switch
        {
            "List" or "Info" or "Sightings" or "Comets" => TranslateLines(__result),
            "Debug" or "FrameCost" or "SetRenderPath" => Diagnostics(__result),
            _ => TranslateMessage(__result)
        };
    }

    private static string TranslateLines(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            lines[i] = line.StartsWith("- ", StringComparison.Ordinal) ? "- " + TranslateLine(line[2..]) : TranslateLine(line);
        }
        return string.Join('\n', lines);
    }

    private static string TranslateLine(string line)
    {
        if (line.Length == 0) return line;
        if (Strings.Value.Text.TryGetValue(line, out var translation)) return translation;
        if (line.StartsWith("Sightings written down: ", StringComparison.Ordinal))
            return line.Replace("Sightings written down: ", "观测记录数：");
        if (line.StartsWith("Comets at world day ", StringComparison.Ordinal))
            return line.Replace("Comets at world day ", "彗星概况，世界第 ").Replace(" (year ", " 天（第 ").Replace("):", " 年）：");
        var comet = Regex.Match(line, @"^([a-z-]+) \(([^)]+)\): (away; returns in |up; phase )(.+)$");
        if (comet.Success)
        {
            string state = (comet.Groups[3].Value + comet.Groups[4].Value)
                .Replace("away; returns in ", "尚未回归，距回归还有 ").Replace(" days (world year ", " 天（世界第 ")
                .Replace(", period ", " 年，周期 ").Replace(" y)", " 年）").Replace("up; phase ", "可见，阶段 ")
                .Replace("; magnitude ", "，星等 ").Replace("; tail ", "，彗尾长度 ").Replace(" deg", "°")
                .Replace("; ra ", "，赤经 ").Replace("; dec ", "，赤纬 ");
            return $"{BodyName(comet.Groups[2].Value)}彗星（{comet.Groups[1].Value}）：{state}";
        }
        if (line.StartsWith('#') && line.Contains(" — alt ")) return Reading(line);
        if (line.StartsWith("Set ", StringComparison.Ordinal) && line.Contains(": #"))
            return line.Replace("Set ", "观测组 ").Replace(": ", "：").Replace("one sighting, nothing yet to compare it with", "只有一次观测，暂无从比较")
                .Replace("moved ", "移动了 ").Replace("held its place ", "位置稳定，").Replace("over ", "历时 ")
                .Replace(" days, to within ", " 天，偏差不超过 ").Replace(" days, ", " 天，").Replace("°/day", "°/天")
                .Replace(" sightings, written before the book kept the sky's angle", " 次观测，记录时尚未收录恒星时角");

        var finding = Regex.Match(line, @"^(.+) — (fixed star|wandering star|comet|unclassified), from (\d+) sightings? (\(.+\)), concluded day (\d+)$");
        if (finding.Success)
        {
            var groups = finding.Groups;
            return $"{BodyName(groups[1].Value)} — {Term(groups[2].Value)}，依据 {groups[3]} 次观测 {groups[4]}，第 {groups[5]} 天判定";
        }
        var figure = Regex.Match(line, @"^(.+): stars=(\d+); segments=(\d+)(?:; drawn by (.+))?$");
        if (figure.Success)
        {
            var groups = figure.Groups;
            string author = groups[4].Success ? "，绘图人：" + groups[4].Value : "";
            return $"{BodyName(groups[1].Value)}：{groups[2]} 颗恒星，{groups[3]} 条连线{author}";
        }
        var info = Regex.Match(line, @"^(.+) (\(#\d+\))(; stars=\d+; segments=\d+.*)?$");
        if (info.Success)
        {
            var details = info.Groups[3].Value.Split("; drawn by ", 2);
            string data = details[0].Replace("; stars=", "，恒星数：").Replace("; segments=", "，连线数：")
                .Replace("; window=", "，最佳观测期：").Replace("; season=", "，季节：").Replace("; state=", "，状态：");
            data = Regex.Replace(data, "[a-zA-Z ]+", match => Strings.Value.Ui.GetValueOrDefault(match.Value, Term(match.Value)));
            return BodyName(info.Groups[1].Value) + " " + info.Groups[2].Value + data + (details.Length > 1 ? "，绘图人：" + details[1] : "");
        }
        int credit = line.IndexOf(" — found by ", StringComparison.Ordinal);
        if (credit >= 0) return BodyName(line[..credit]) + " — 发现者：" + line[(credit + " — found by ".Length)..];
        return BodyName(TranslateMessage(line));
    }

    private static string Reading(string text)
    {
        // A claim's optional name in square brackets belongs to the player.
        var parts = text.Split("  [", 2);
        string reading = Regex.Replace(parts[0], @"day (\d+), ", "第 $1 天 ")
            .Replace(" — alt ", " — 高度角 ").Replace(", az ", "，方位角 ").Replace(", mag ", "，星等 ");
        if (parts.Length == 1) return reading;
        string name = parts[1].EndsWith(']') ? parts[1][..^1] : parts[1];
        return reading + "  [" + BodyName(name) + "]";
    }

    private static readonly (Regex Pattern, string Result)[] Replies =
    [
        (new(@"^Constellation not found: (.+)$"), "找不到星座：$1"),
        (new(@"^Authored constellation not found: (.+)$"), "找不到预设星座：$1"),
        (new(@"^Named a wandering star (.+)\.$"), "已将游星命名为“$1”。"),
        (new(@"^Named constellation #(\d+)\.$"), "已为星座 #$1 命名。"),
        (new(@"^Removed segment from constellation #(\d+)\.$"), "已从星座 #$1 擦除一条连线。"),
        (new(@"^Deleted constellation #(\d+)\.$"), "已删除星座 #$1。"),
        (new(@"^Selected constellation #(\d+)\.$"), "已选中星座 #$1。"),
        (new(@"^Connected stars (\d+) and (\d+) in constellation #(\d+)\.$"), "已在星座 #$3 中连接恒星 $1 和 $2。"),
        (new(@"^(.+) is no longer credited to anybody\.$"), "已取消“$1”的署名。"),
        (new(@"^(.+) was found by (.+)\.$"), "“$1”的发现者为 $2。"),
        (new(@"^(.+) was drawn by (.+)\.$"), "“$1”的绘图人为 $2。"),
        (new(@"^No sighting (.+) in this book\.$"), "书中没有观测记录 $1。"),
        (new(@"^No set (\d+) in this book\.$"), "书中没有第 $1 组观测记录。"),
        (new(@"^No wandering star called (.+) in this book\. Use the name you gave it, from \.stars sightings or the book's own page\.$"), "书中没有名为“$1”的游星。请用 .stars sightings 或翻阅书页确认你起的名字。"),
        (new(@"^Writing (.+) down as a wanderer\. These sightings do not settle on one body yet, so nothing can be aimed at it — sight it again\.$"), "正在将 $1 记为游星。现有记录还无法锁定唯一的天体，请再观测一次。"),
        (new(@"^Could not update constellation book: (.+)$"), "无法更新星座日志：$1"),
        (new(@"^Could not update the planet book: (.+)$"), "无法更新行星记录：$1"),
        (new(@"^Could not write the sighting down: (.+)$"), "无法写入观测记录：$1"),
        (new(@"^Could not write the conclusion down: (.+)$"), "无法写入观测结论：$1")
    ];

    private static string TranslateMessage(string text)
    {
        if (!Chinese || string.IsNullOrEmpty(text)) return text;
        if (Strings.Value.Text.TryGetValue(text, out var translation)) return translation;
        if (text is "Hold a writable or written constellation book in either hand." or
            "Hold a written constellation book in either hand." or
            "Writing constellations requires ink and quill in your inventory.") return Label(text);
        if (text.StartsWith("Usage: .stars ", StringComparison.Ordinal)) return text.Replace("Usage: ", "用法：");
        var built = Regex.Match(text, @"^Built (.+) \((.+)\) as constellation #(\d+): stars=(\d+); segments=(\d+)\.$");
        if (built.Success)
            return "已绘制" + BodyName(built.Groups[1].Value) + built.Result("（$2），星座 #$3，$4 颗恒星，$5 条连线。");
        var unavailable = Regex.Match(text, @"^Authored constellation (.+) needs at least two available stars\.$");
        if (unavailable.Success) return "绘制" + BodyName(unavailable.Groups[1].Value) + "至少需要两颗可用的恒星。";
        var record = Regex.Match(text, @"^Sighting #(\d+) written down: (day .+)\.$");
        if (record.Success) return $"已记下观测 #{record.Groups[1]}：{Reading(record.Groups[2].Value)}。";
        var writing = Regex.Match(text, @"^Writing (.+) down as ([a-z]+)\.\.\.$");
        if (writing.Success) return $"正在将 {writing.Groups[1]} 记为{Term(writing.Groups[2].Value)}……";
        var claim = Regex.Match(text, @"^Written down as (.+?): (.+), from (\d+) sightings?\.( Your instruments call it that from now on\.)?$");
        if (claim.Success)
        {
            var groups = claim.Groups;
            string bound = groups[4].Success ? "今后所有仪器都会使用这个名字。" : "";
            return $"已记为{Term(groups[1].Value)}：{BodyName(groups[2].Value)}，依据 {groups[3]} 次观测。{bound}";
        }
        foreach (var (pattern, result) in Replies)
        {
            var match = pattern.Match(text);
            if (match.Success) return match.Result(result);
        }
        return text;
    }

    private static string Diagnostics(string text)
    {
        if (text.StartsWith("lat=", StringComparison.Ordinal))
            return text.Replace("lat=", "纬度=").Replace("wrap=", "纬度循环=").Replace("sidereal=", "恒星时角=")
                .Replace("gate=ok", "观测条件=正常").Replace("hovered=", "指向恒星=").Replace("selected=", "选中星座=")
                .Replace("guideEmphasis=", "突出指引星=").Replace("skyExposure=", "天空可见性=").Replace("eyeY=", "视点高度=")
                .Replace("rainMapY=", "降雨图高度=").Replace("sunlightAtEye=", "视点日照=").Replace("selectedBookConstellation=", "书中选定星座=")
                .Replace("note=the star pass is occluded by terrain and is not gated on this", "注：星空渲染受地形遮挡，不受此值控制")
                .Replace("=open", "=无遮挡").Replace("=blocked", "=被遮挡").Replace("=unknown", "=未知").Replace("=none", "=无")
                .Replace("=true", "=是").Replace("=false", "=否");
        if (text.StartsWith("AstraTerra frame cost: ", StringComparison.Ordinal))
            return text.Replace("AstraTerra frame cost: ", "AstraTerra 渲染耗时：").Replace("fps=", "帧率=").Replace("frame=", "每帧=")
                .Replace("peak ", "峰值 ").Replace("% of frame", "% 帧耗时").Replace(", drew ", "，绘制帧数 ").Replace(" calls/frame", " 次调用/帧").Replace("; none", "; 无");
        return text.Replace("No frame cost measured yet. The first window closes after ", "暂无帧耗时数据，首次统计需运行 ")
            .Replace(" seconds of play.", " 秒。").Replace("Sky rendering paths: ", "天空渲染项目：").Replace("=on", "=开").Replace("=off", "=关")
            .Replace(". Costs are reported in the debug log every ", "。耗时统计写入调试日志，间隔 ").Replace(" seconds.", " 秒。")
            .Replace("Usage: .stars", "用法：.stars");
    }

    private static void ServerCommand(ref string __1, EnumChatType __2)
    {
        if (!Chinese || __2 is not (EnumChatType.CommandSuccess or EnumChatType.CommandError) || string.IsNullOrEmpty(__1)) return;
        if (Strings.Value.Server.TryGetValue(__1, out var translation))
        {
            __1 = translation;
            return;
        }
        if (__1.StartsWith("AstraTerra astronomy catalog loaded: stars=", StringComparison.Ordinal))
            __1 = __1.Replace("AstraTerra astronomy catalog loaded: stars=", "AstraTerra 星表已加载，恒星数：")
                .Replace("; guideGroups=", "，指引星组数：").Replace("; skyCultures=", "，星空文化数：").Replace(".", "。");
        else if (__1.StartsWith("Teleporting to latitude ", StringComparison.Ordinal))
            __1 = Regex.Replace(__1, @"^Teleporting to latitude (.+) near target (.+): x=(.+); y=(.+); z=(.+)\.$", "正在传送到纬度 $1（目标纬度 $2），坐标 x=$3，y=$4，z=$5。");
        else if (__1.StartsWith("Gave The Wanderers naming ", StringComparison.Ordinal))
            __1 = Regex.Replace(__1, @"^Gave The Wanderers naming (\d+) planets\. Hold it in either hand and the sextant and astrolabe will use those names\.$", "已给予《游星录》，其中记有 $1 颗行星的名字。任一只手持书，六分仪和星盘就会使用这些名字。");
        else
        {
            var book = Regex.Match(__1, @"^(Gave|Cannot create|Could not give) (Star Catalog|The Zodiac|The Wanderers)(: | with )(.+)$");
            if (!book.Success) return;
            string title = "《" + Strings.Value.Books[book.Groups[2].Value] + "》";
            string detail = book.Groups[4].Value;
            __1 = book.Groups[1].Value switch
            {
                "Gave" => "已给予" + title + "，收录了 " + detail.Replace(" constellations. Hold it in either hand to test the sky overlay and astrolabe.", " 个星座。任一只手持书即可查看星空连线和星盘读数。"),
                "Could not give" => "无法给予" + title + "，请腾出一个物品栏空位后再试。",
                _ => "无法生成" + title + "：" + detail.Replace("the astronomy catalog is not loaded.", "尚未加载星表。")
            };
        }
    }
}
