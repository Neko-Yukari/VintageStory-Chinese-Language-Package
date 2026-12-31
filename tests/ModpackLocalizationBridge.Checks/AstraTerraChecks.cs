using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using VscnLanguagePack;

internal static class AstraTerraChecks
{
    public static void Run(Assembly mod)
    {
        var survival = Assembly.Load("VSSurvivalMod");
        Assembly.Load("VintagestoryLib");
        var patcher = new Harmony("vscnlangpack.astraterra.check");
        AstraTerraLocalization.ApplyPatches(patcher, mod);
        Type TypeOf(string type) => mod.GetType("AstraTerra." + type, true)!;
        object? Call(string type, string name, params object?[] args) =>
            AccessTools.DeclaredMethod(TypeOf(type), name).Invoke(null, args);

        bool supportsDialogs = typeof(GuiElementEditableTextBase).GetMethod("SetValue", [typeof(string), typeof(bool)])?.ReturnType == typeof(bool);
        foreach (var dialog in new[] { "Client.Hud.ConstellationNameDialog", "Client.Hud.PlanetNameDialog" })
        {
            var compose = AccessTools.DeclaredMethod(TypeOf(dialog), "Compose");
            bool patched = Harmony.GetPatchInfo(compose)?.Owners.Contains(patcher.Id) == true;
            if (patched != supportsDialogs) throw new Exception("Unexpected naming dialog patch: " + dialog);
        }
        Console.WriteLine($"AstraTerra naming dialogs patched: {supportsDialogs}");
        Equal(Lang.Get("astraterra:item-brasstelescope"), "黄铜望远镜");
        Equal(Lang.Get("game:astraterra-handbook-skydisc-title"), "天文学：天象盘");
        CheckHandbook();
        Equal(Lang.Get("astraterra:starplate-footer", 2, 12), "第 2 幅，共 12 幅 — 滚动滚轮翻页");
        var draw = Enum.Parse(TypeOf("Client.Observation.ObservationMode"), "Draw");
        const string modes = "Client.Observation.TelescopeObservationState";
        Equal(Call(modes, "ModeLabel", draw), "绘制星座");
        var optics = TypeOf("Observation.TelescopeOptics").GetField("Brass")!.GetValue(null);
        Equal(Call("Client.Rendering.TelescopeScopeRenderer", "TitleText", optics, 1, false, draw, null),
            "黄铜望远镜    ·    2×    ·    绘制星座");
        Equal(Call("Astronomy.AstrolabeService", "CompassPoint", 45d), "东北");
        Equal(Call("Client.Rendering.AstrolabePlannerRenderer", "FormatForecastOffset", 73d, 24d), "+3 天 1 小时");
        var sextant = TypeOf("Observation.SextantOptics").GetField("Brass")!.GetValue(null);
        Equal(Call("Client.Rendering.SextantViewRenderer", "HintText", sextant),
            "按住左键下拉，让天体对准地平线\n\n滚轮：转动指标臂 5′\n\n中键：切换网格\n\nCtrl + 中键：切换遮光镜\n\n潜行：记下读数");
        Equal(Call("Client.Rendering.StarPlatePages", "Count", 12, "star"), "12 颗恒星");
        Call("Observation.SkyDiscReadingState", "ReportMark", "Scratched at 257.5°.");
        Equal(TypeOf("Observation.SkyDiscReadingState").GetProperty("LastMarkMessage")!.GetValue(null), "已刻在 257.5° 处。");
        Equal(Call("Commands.StarsClientCommands", "SetDaylightStars", "off"), "已关闭白昼观星。恒星可见度恢复为随日光变化。");
        Equal(Call("Commands.StarsClientCommands", "SetDaylightStars", "关"), "用法：.stars daylight-stars on|off");

        var bridge = typeof(AstraTerraLocalization);
        var reply = AccessTools.DeclaredMethod(bridge, "TranslateMessage");
        var line = AccessTools.DeclaredMethod(bridge, "TranslateLine");
        Equal(line.Invoke(null, ["Orion (#3); stars=7; segments=6; window=December-February; season=winter; state=below horizon; drawn by Sky"]),
            "猎户座 (#3)，恒星数：7，连线数：6，最佳观测期：12 月-2 月，季节：冬季，状态：在地平线下，绘图人：Sky");
        Equal(line.Invoke(null, ["halley (Halley): away; returns in 270 days (world year 3.11, period 75.32 y)"]),
            "哈雷彗星（halley）：尚未回归，距回归还有 270 天（世界第 3.11 年，周期 75.32 年）");
        Equal(line.Invoke(null, ["#2 day 4, 20:05 — alt +12° 06′, az 58° 04′, mag -1.2  [Red Star]"]),
            "#2 第 4 天 20:05 — 高度角 +12° 06′，方位角 58° 04′，星等 -1.2  [Red Star]");
        Equal(reply.Invoke(null, ["Built Orion (Ori) as constellation #5: stars=7; segments=6."]),
            "已绘制猎户座（Ori），星座 #5，7 颗恒星，6 条连线。");
        Equal(reply.Invoke(null, ["Named a wandering star My Red Star."]), "已将游星命名为“My Red Star”。");
        var command = AccessTools.DeclaredMethod(bridge, "ServerCommand");
        object?[] chat = ["AstraTerra server command is not initialized.", EnumChatType.OthersMessage];
        command.Invoke(null, chat);
        Equal(chat[0], "AstraTerra server command is not initialized.");
        chat[1] = EnumChatType.CommandError;
        command.Invoke(null, chat);
        Equal(chat[0], "AstraTerra 服务器命令尚未初始化。");
        var item = (Item)Activator.CreateInstance(survival.GetType("Vintagestory.GameContent.ItemBook", true)!)!;
        var stack = new ItemStack(item);
        stack.Attributes.SetString("title", "The Zodiac");
        Equal(item.GetHeldItemName(stack), "The Zodiac");
        stack.Attributes.SetString("astraterraBookId", "zodiac");
        Equal(item.GetHeldItemName(stack), "黄道十二宫");
        const string pages = "Constellations\r\n- Scorpius: stars=6; segments=5; drawn by Red Moon";
        stack.Attributes.SetString("text", pages);
        object?[] arguments = [stack];
        AccessTools.DeclaredMethod(bridge, "BookPages").Invoke(null, arguments);
        Equal(((ItemStack)arguments[0]!).Attributes.GetString("text"), "星座\n- 天蝎座：6 颗恒星，5 条连线，绘图人：Red Moon");
        Equal(stack.Attributes.GetString("text"), pages);
        Equal(stack.Attributes.GetString("title"), "The Zodiac");
        var preface = (string)TypeOf("Constellations.PreparedBookPrefaces").GetField("Zodiac")!.GetRawConstantValue()!;
        foreach (var paragraph in preface.Split("\n\n"))
            if (Equals(line.Invoke(null, [paragraph]), paragraph)) throw new Exception("Untranslated Zodiac preface");
        Lang.ChangeLanguage("en");
        Equal(item.GetHeldItemName(stack), "The Zodiac");
        Equal(Call(modes, "ModeLabel", draw), "Create Constellation");
        Equal(Call("Astronomy.AstrolabeService", "CompassPoint", 45d), "NE");
        patcher.UnpatchAll(patcher.Id);
        Console.WriteLine("PASS: AstraTerra instruments, commands, replies, journal isolation and English fallback.");
    }

    private static void CheckHandbook()
    {
        // The handbook uses VTML, which leaves HTML entities such as &bull; visible to players.
        foreach (var (page, bullets) in new[]
        {
            ("overview", 6), ("nightsky", 0), ("telescopes", 2), ("sextant", 0), ("skydisc", 0),
            ("astrolabe", 4), ("constellations", 4), ("wanderingstars", 0), ("cometsandshowers", 0)
        })
        {
            string key = $"game:astraterra-handbook-{page}-text";
            var tokens = VtmlParser.Tokenize(null!, Lang.Get(key));
            string visible = string.Concat(tokens.Select(token => token is VtmlTextToken text
                ? text.Text : ((VtmlTagToken)token).ContentText));
            if (visible == key || visible.Contains("&bull;") || visible.Contains('\uFFFD') ||
                visible.Count(c => c == '•') != bullets)
                throw new InvalidOperationException($"Invalid handbook text in {key}, expected {bullets} list markers.");
        }
    }

    private static void Equal(object? actual, string expected)
    {
        if (!Equals(expected, actual)) throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
    }
}
