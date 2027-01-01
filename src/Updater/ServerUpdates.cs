using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.Common;
using Vintagestory.ModDb;

namespace VscnLanguagePackUpdater;

internal static class ServerUpdates
{
    internal static readonly ManagedMod[] Targets = [ManagedMod.LanguagePack, ManagedMod.Updater];

    internal static void Run(ICoreAPI api, ModLoader loader, IEnumerable<string>? disabledMods,
        StartupPackages? startup = null)
    {
        void Log(string message) => api.Logger.Notification("[VSCN] {0}", message);
        void Warn(string message) => api.Logger.Warning("[VSCN] {0}", message);

        try
        {
            var config = UpdaterConfig.Load(api);
            if (config is not { Enabled: true }) return;
            var disabled = new HashSet<string>(disabledMods ?? [], StringComparer.OrdinalIgnoreCase);
            if (ModDbUtil.ModBlockList is { } blocked) disabled.UnionWith(blocked.Keys);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(config.ServerStartupTimeoutSeconds));
            using var client = new GitHubReleaseClient(TimeSpan.FromSeconds(config.HttpTimeoutSeconds), config, warn: Warn);
            // Wait for both downloads, including cancellation and cleanup, before the next loading phase.
            Task.Run(() => RunAsync(client, config, loader.ModSearchPaths, disabled, Log, Warn, timeout.Token, startup))
                .GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            ReportFailure("开服前更新超时，将继续加载本地模组。");
        }
        catch (Exception ex)
        {
            ReportFailure($"开服前更新失败，将继续加载本地模组：{ex.Message}");
        }

        void ReportFailure(string message)
        {
            Warn(message);
            if (startup is { NotifyOnFailure: true }) startup.Messages.Enqueue(message);
        }
    }

    internal static async Task RunAsync(GitHubReleaseClient client, UpdaterConfig config, IReadOnlyCollection<string> roots,
        ISet<string> disabled, Action<string> log, Action<string> warn, CancellationToken token,
        StartupPackages? startup = null)
    {
        var targets = Targets.Where(target => !disabled.Contains(target.Id)).ToArray();
        if (!config.Enabled || targets.Length == 0) return;
        if (startup is not null) startup.NotifyOnFailure = config.NotifyOnFailure;

        log(startup is null ? "开始检查汉化包和更新器版本，完成后将扫描服务器模组。"
            : "开始检查汉化包和更新器版本，完成后将加载模组资源。");
        var releases = await client.GetLatestReleasesAsync(targets, token);
        await Task.WhenAll(releases.Select(InstallAsync));

        async Task InstallAsync(GitHubRelease release)
        {
            try
            {
                var loaded = startup?.Loaded.GetValueOrDefault(release.Mod.Id);
                var mode = startup is null ? UpdateMode.ServerStartup : UpdateMode.BeforeAssets;
                var status = await PackageUpdate.ApplyAsync(client, release, config, roots, loaded?.Path, loaded?.Version,
                    warn, token, mode, disabled, startup?.Packages);
                if (status is null) return;
                log(status);
                startup?.Messages.Enqueue(status);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                var message = $"{release.Mod.Name}更新失败：{ex.Message}";
                warn(message);
                if (config.NotifyOnFailure) startup?.Messages.Enqueue(message);
            }
        }
    }

    internal static void SuppressLegacyChecks(ICoreAPI api, Mod mod)
    {
        // Through 27.1.1 neither side knows the startup flag. 27.1.2/3 only check it on dedicated servers.
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        const string owner = "studio.vscn.serverstartup.legacy";
        try
        {
            foreach (var system in mod.Systems)
            {
                var type = system.GetType().BaseType;
                if (type?.FullName != "VscnLanguagePackUpdater.CompanionUpdateModSystem") continue;
                var schedule = type.GetMethod("ScheduleUpdates", flags) ?? type.GetMethod("ScheduleBackgroundUpdates", flags);
                if (schedule is null || Harmony.GetPatchInfo(schedule)?.Owners.Contains(owner) == true) continue;
                new Harmony(owner).Patch(schedule, new HarmonyMethod(typeof(ServerUpdates), nameof(AllowBackgroundCheck)));
            }
        }
        catch (Exception ex) { api.Logger.Warning("[VSCN] 无法跳过旧版后台检查：{0}", ex.Message); }
    }

    private static bool AllowBackgroundCheck(ICoreAPI __0)
    {
        if (__0 is ICoreClientAPI { IsSinglePlayer: false }) return true;
        if (AppContext.TryGetSwitch(UpdaterConstants.ServerStartupSwitch, out var handled) && handled) return false;
        return !__0.ObjectCache.ContainsKey(UpdaterConstants.ServerStartupSwitch);
    }
}
