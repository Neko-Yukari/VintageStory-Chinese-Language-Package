using System.Reflection;
using System.Runtime.Loader;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.Common;
using VscnLanguagePackUpdater;

// .NET looks up this exact type and method before the game enters Main.
public static class StartupHook
{
    public static void Initialize()
    {
        if (Assembly.GetEntryAssembly()?.GetName().Name is not ("VintagestoryServer" or "Vintagestory")) return;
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
        __state = false;
        if (___api is not ICoreServerAPI api || !ReferenceEquals(api.ModLoader, __instance)) return;
        if (api.Server.IsDedicated)
        {
            AppContext.SetSwitch(UpdaterConstants.ServerStartupSwitch, true);
        }
        else
        {
            // A single client process can open several worlds. Mark only this server and its next client scan.
            if (!api.ObjectCache.TryAdd(UpdaterConstants.ServerStartupSwitch, true)) return;
            StartupPackages.MarkSinglePlayerChecked();
        }
        __state = true;
        ServerUpdates.Run(api, __instance, disabledModsByIdAndVersion);
    }

    private static void AfterLoad(ModLoader __instance, ICoreAPI ___api, bool __state)
    {
        if (!__state) return;
        foreach (var target in ServerUpdates.Targets)
        {
            var mod = __instance.GetMod(target.Id);
            if (mod is null) continue;
            ___api.Logger.Notification("[VSCN] 本次启动已加载{0} {1}。", target.Name, mod.Info?.Version ?? "（版本未知）");
            ServerUpdates.SuppressLegacyChecks(___api, mod);
        }
    }
}
