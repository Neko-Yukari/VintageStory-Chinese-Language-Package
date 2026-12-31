using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace VscnLanguagePack;

/// <summary>Version-specific supplements for missing language keys and UI text outside lang files.</summary>
public sealed partial class ModpackLocalization : ModSystem
{
    private sealed record Replacement(string Original, string Translation);

    private sealed class Translations
    {
        public required string Version { get; init; }
        public Dictionary<string, string> Keys { get; init; } = [];
        public Dictionary<string, Replacement> Overrides { get; init; } = [];
        public Dictionary<string, string> Settings { get; init; } = [];
        public Dictionary<string, string[]> Methods { get; init; } = [];
        public Dictionary<string, string> Text { get; init; } = [];
        public Dictionary<string, string> Display { get; init; } = [];
    }

    private static readonly Dictionary<string, Translations> Catalog = ReadCatalog();
    private static readonly Dictionary<string, Translations> Active = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> TargetMods = Catalog
        .SelectMany(mod => mod.Value.Methods.Keys.Select(type => (type, mod.Key)))
        .ToDictionary(pair => pair.type, pair => pair.Key);
    private Harmony? harmony;

    private static Dictionary<string, Translations> ReadCatalog()
    {
        using var stream = typeof(ModpackLocalization).Assembly.GetManifestResourceStream("modpack.runtime.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, Translations>>(stream)!;
    }

    public override double ExecuteOrder() => -10000;
    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;

    public override void StartPre(ICoreAPI api)
    {
        foreach (var (id, entry) in Catalog)
        {
            var version = id == "game" ? GameVersion.ShortGameVersion : api.ModLoader.GetMod(id)?.Info?.Version;
            if (version == entry.Version) Active[id] = entry;
        }
        if (Active.Count == 0) return;

        harmony = new Harmony("vscnlangpack.modpack");
        if (Active.Values.Any(entry => entry.Keys.Count + entry.Overrides.Count > 0))
        {
            foreach (string name in new[] { "Load", "PreLoad", "PreLoadModWorldConfig" })
            {
                TryInstall(name, () => harmony.Patch(AccessTools.DeclaredMethod(typeof(TranslationService), name),
                    postfix: new HarmonyMethod(typeof(ModpackLocalization), nameof(AfterLoad))));
            }
            if (Lang.AvailableLanguages.TryGetValue("zh-cn", out var service) && service is TranslationService chinese)
                TryInstall("zh-cn", () => ApplyKeys(chinese));
        }
        if (Active.ContainsKey("commercially") || Active.ContainsKey("yangtransport"))
        {
            TryInstall("chat", () => harmony.Patch(
                AccessTools.Method("Vintagestory.Client.NoObf.HudDialogChat:OnNewServerToClientChatLine"),
                prefix: new HarmonyMethod(typeof(ModpackLocalization), nameof(TranslateNotice))));
        }
        foreach (var (id, entry) in Active)
        {
            if (entry.Methods.Count == 0 && id != "integratedmodmanager") continue;
            if (api.ModLoader.GetMod(id) is not { } mod) continue;
            var assemblies = mod.Systems.Select(system => system.GetType().Assembly).Distinct().ToArray();
            Type FindType(string name) => assemblies.Select(a => a.GetType(name)).FirstOrDefault(t => t != null)
                ?? throw new TypeLoadException(name);

            if (id == "integratedmodmanager" && Active.Values.Any(mod => mod.Settings.Count > 0))
                TryInstall(id, () => PatchSettings(harmony, FindType("IntegratedModManager.Config.ImmLocalization")));
            foreach (var (typeName, methods) in entry.Methods)
            {
                foreach (string method in methods)
                    TryInstall($"{typeName}.{method}", () => PatchText(harmony, FindType(typeName), method));
            }
        }

        void TryInstall(string target, Action install)
        {
            try { install(); }
            catch (Exception ex) { api.Logger.Warning("[VSCN] Could not localize {0}: {1}", target, ex.Message); }
        }
    }

    public override void Dispose()
    {
        if (harmony == null) return;
        harmony.UnpatchAll(harmony.Id);
        harmony = null;
        RestoreKeys();
        Active.Clear();
    }

    // These server-side calls send the literal missing key to the client's chat window.
    private static void TranslateNotice(int groupId, ref string message, EnumChatType chattype)
    {
        if (groupId != 0 || Lang.CurrentLocale != "zh-cn") return;
        if ((chattype == EnumChatType.Notification && message == "yangtransport:conductorlocust-ui-stub" && Active.ContainsKey("yangtransport")) ||
            (chattype == EnumChatType.OwnMessage && message == "viconomy:doesnt-own" && Active.ContainsKey("commercially")))
            message = Lang.GetUnformatted(message);
    }

    // IMM passes a resolver to its page formatter. Restrict changes to client-side labels and
    // descriptions on the selected mod's page. Option codes and config values bypass the resolver.
    private static void PatchSettings(Harmony patcher, Type type)
    {
        var formatter = AccessTools.GetDeclaredMethods(type).Single(m => m.Name == "LocalizePage" && m.GetParameters().Length == 3);
        patcher.Patch(formatter, prefix: new HarmonyMethod(typeof(ModpackLocalization), nameof(LocalizeSettings)));
    }

    private static void LocalizeSettings(object page, ref System.Func<string?, string> resolve)
    {
        if (Lang.CurrentLocale != "zh-cn" || resolve.Method.Name != "Resolve") return;
        if (AccessTools.Field(page.GetType(), "ModId")?.GetValue(page) is not string id ||
            !Active.TryGetValue(id, out var mod) || mod.Settings.Count == 0) return;
        var original = resolve;
        resolve = source =>
        {
            string label = original(source);
            return mod.Settings.GetValueOrDefault(label.Trim(), label);
        };
    }

    // In 1.22 a service has a single exact-key cache. In 1.23 the game routes each key to a
    // bucket. Use the game's own routing and leave wildcard and regular expression caches alone.
    private static readonly FieldInfo? Buckets = AccessTools.DeclaredField(typeof(TranslationService), "buckets");
    private static readonly MethodInfo? SelectBucket = AccessTools.DeclaredMethod(typeof(TranslationService), "getBucketForKey");
    private static readonly FieldInfo Entries = AccessTools.DeclaredField(SelectBucket?.ReturnType ?? typeof(TranslationService), "entryCache");
    // Reloads replace the caches, and multiple services can coexist. Track edits per cache
    // without keeping a discarded language dictionary alive until the world closes.
    private sealed record Change(string? Previous, string Translation);
    private static readonly ConditionalWeakTable<IDictionary<string, string>, Dictionary<string, Change>> Changes = new();

    private static void AfterLoad(TranslationService __instance, bool lazyLoad)
    {
        if (!lazyLoad && __instance.LanguageCode == "zh-cn") ApplyKeys(__instance);
    }

    private static void ApplyKeys(TranslationService service)
    {
        object? buckets = Buckets?.GetValue(service);
        if (Entries == null || (SelectBucket != null && buckets == null)) return;
        foreach (var mod in Active.Values)
        {
            foreach (var (key, value) in mod.Keys) Set(key, null, value);
            foreach (var (key, replacement) in mod.Overrides) Set(key, replacement.Original, replacement.Translation);
        }

        void Set(string key, string? expected, string value)
        {
            object? bucket = SelectBucket?.Invoke(service, [buckets, key]) ?? service;
            if (Entries.GetValue(bucket) is not IDictionary<string, string> entries) return;
            entries.TryGetValue(key, out string? previous);
            if (previous != expected) return;
            Changes.GetOrCreateValue(entries)[key] = new Change(previous, value);
            entries[key] = value;
        }
    }

    private static void RestoreKeys()
    {
        foreach (var (entries, changes) in Changes)
        {
            foreach (var (key, change) in changes)
            {
                if (!entries.TryGetValue(key, out var current) || current != change.Translation) continue;
                if (change.Previous == null) entries.Remove(key);
                else entries[key] = change.Previous;
            }
        }
        Changes.Clear();
    }
}
