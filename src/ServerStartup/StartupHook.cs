using System.Reflection;
using System.Runtime.Loader;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.Common;
using VscnLanguagePackUpdater;

// .NET looks up this exact type and method before the server enters Main.
public static class StartupHook
{
    public static void Initialize()
    {
        if (Assembly.GetEntryAssembly()?.GetName().Name != "VintagestoryServer") return;
        // The game's resolver for Lib/ (including Harmony and MonoMod) is registered later, in Main.
        AssemblyLoadContext.Default.Resolving += ResolveLibrary;
        try
        {
            ServerStartup.Install();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[VSCN] 无法启用开服前更新，将继续启动服务器：{ex.GetBaseException().Message}");
        }
        finally { AssemblyLoadContext.Default.Resolving -= ResolveLibrary; }
    }

    private static Assembly? ResolveLibrary(AssemblyLoadContext context, AssemblyName name)
    {
        if (name.Name is null || name.Name != Path.GetFileName(name.Name)) return null;
        var path = Path.Combine(AppContext.BaseDirectory, "Lib", name.Name + ".dll");
        return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
    }
}

internal static class ServerStartup
{
    private static readonly Harmony Patches = new("studio.vscn.serverstartup");

    internal static void Install()
    {
        // 1.23 adds a side argument to the overload that collects mods from disk.
        var load = typeof(ModLoader).GetMethod(nameof(ModLoader.LoadMods), [typeof(IEnumerable<string>)])
            ?? typeof(ModLoader).GetMethod(nameof(ModLoader.LoadMods), [typeof(EnumAppSide), typeof(IEnumerable<string>)])
            ?? throw new MissingMethodException(typeof(ModLoader).FullName, nameof(ModLoader.LoadMods));
        Patches.Patch(load, new HarmonyMethod(typeof(ServerStartup), nameof(BeforeLoad)),
            new HarmonyMethod(typeof(ServerStartup), nameof(AfterLoad)));
    }

    private static void BeforeLoad(ModLoader __instance, ICoreAPI ___api, IEnumerable<string>? disabledModsByIdAndVersion,
        out bool __state)
    {
        __state = ___api is ICoreServerAPI api && api.Server.IsDedicated && ReferenceEquals(api.ModLoader, __instance);
        if (!__state) return;
        AppContext.SetSwitch(UpdaterConstants.ServerStartupSwitch, true);
        void Log(string message) => ___api.Logger.Notification("[VSCN] {0}", message);
        void Warn(string message) => ___api.Logger.Warning("[VSCN] {0}", message);

        try
        {
            var config = UpdaterConfig.Load(___api);
            if (config is null) return;
            var disabled = new HashSet<string>(disabledModsByIdAndVersion ?? [], StringComparer.OrdinalIgnoreCase);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(config.ServerStartupTimeoutSeconds));
            using var client = new GitHubReleaseClient(TimeSpan.FromSeconds(config.HttpTimeoutSeconds), config, warn: Warn);
            // Wait for both installers (including cancellation and file cleanup) before the loader enumerates any ZIP.
            Task.Run(() => ServerUpdates.RunAsync(client, config, __instance.ModSearchPaths, disabled, Log, Warn, timeout.Token))
                .GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            Warn("开服前更新超时，将继续加载本地模组。");
        }
        catch (Exception ex)
        {
            Warn($"开服前更新失败，将继续加载本地模组：{ex.Message}");
        }
    }

    private static void AfterLoad(ModLoader __instance, ICoreAPI ___api, bool __state)
    {
        if (!__state) return;
        foreach (var target in ServerUpdates.Targets)
        {
            var mod = __instance.GetMod(target.Id);
            if (mod is null) continue;
            ___api.Logger.Notification("[VSCN] 本次启动已加载{0} {1}。", target.Name, mod.Info.Version);
            try { SuppressLegacyCheck(mod); }
            catch (Exception ex) { ___api.Logger.Warning("[VSCN] 无法跳过旧版后台检查：{0}", ex.Message); }
        }
    }

    private static void SuppressLegacyCheck(Mod mod)
    {
        // Releases through 27.1.1 predate the switch. Each ZIP has its own copy of this class.
        foreach (var system in mod.Systems)
        {
            var type = system.GetType().BaseType;
            if (type?.FullName != "VscnLanguagePackUpdater.CompanionUpdateModSystem") continue;
            if (type.GetMethod("ScheduleUpdates", BindingFlags.NonPublic | BindingFlags.Instance) is null) continue;
            var start = type.GetMethod(nameof(ModSystem.StartServerSide),
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (start is not null) Patches.Patch(start, new HarmonyMethod(typeof(ServerStartup), nameof(SkipLegacyCheck)));
        }
    }

    private static bool SkipLegacyCheck(ModSystem __instance)
    {
        // Keep the legacy server-local advertisement even when its scheduler is suppressed.
        __instance.Mod.Info.Side = EnumAppSide.Server;
        return false;
    }
}
