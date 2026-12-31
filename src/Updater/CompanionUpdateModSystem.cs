using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace VscnLanguagePackUpdater;

public abstract class CompanionUpdateModSystem : ModSystem
{
    private readonly ManagedMod companion;
    private CancellationTokenSource? stopping;

    private protected CompanionUpdateModSystem(ManagedMod companion) => this.companion = companion;

    public override void StartClientSide(ICoreClientAPI api) => ScheduleBackgroundUpdates(api, companion);

    public override void StartServerSide(ICoreServerAPI api)
    {
        if (!api.Server.IsDedicated) return;

        // VS disables mismatched client versions of advertised universal mods, even when optional.
        Mod.Info.Side = EnumAppSide.Server;

        if (AppContext.TryGetSwitch(UpdaterConstants.ServerStartupSwitch, out var handled) && handled) return;

        // Both ZIPs include this system. Let the standalone updater handle both packages when present.
        if (companion == ManagedMod.Updater && api.ModLoader.IsModEnabled(ManagedMod.Updater.Id)) return;
        ScheduleBackgroundUpdates(api, ManagedMod.LanguagePack, ManagedMod.Updater);
    }

    private void ScheduleBackgroundUpdates(ICoreAPI api, params ManagedMod[] targets)
    {
        var server = api.Side == EnumAppSide.Server;
        var config = UpdaterConfig.Load(api);
        if (config is not { Enabled: true }) return;

        stopping = new CancellationTokenSource();
        var token = stopping.Token;
        var logger = api.Logger;
        api.Event.RegisterCallback(elapsed =>
        {
            if (token.IsCancellationRequested) return;
            var roots = api.ModLoader.Mods.Select(mod => Path.GetDirectoryName(mod.SourcePath))
                .OfType<string>().Append(GamePaths.BinariesMods).Append(GamePaths.DataPathMods).Distinct(InstalledPackage.Paths).ToArray();
            foreach (var target in targets)
            {
                var loaded = api.ModLoader.GetMod(target.Id);
                var loadedSource = loaded?.SourcePath;
                PackageVersion.TryParse(loaded?.Info?.Version, out var loadedVersion);
                if (server) logger.Notification("[VSCN] 检查{0}更新，当前版本：{1}。", target.Name, loaded?.Info?.Version ?? "未加载");
                _ = Task.Run(() => CheckAsync(target, roots, loadedSource, loadedVersion), token);
            }
        }, config.CheckDelayMilliseconds, permittedWhilePaused: true);

        async Task CheckAsync(ManagedMod target, string[] roots, string? loadedSource, PackageVersion? loadedVersion)
        {
            void Log(string message) => logger.Warning("[VSCN] {0}", message);
            try
            {
                using var client = new GitHubReleaseClient(TimeSpan.FromSeconds(config.HttpTimeoutSeconds), config, warn: Log);
                var release = await client.GetLatestReleaseAsync(target, token);
                var mode = server ? UpdateMode.RunningServer : UpdateMode.Client;
                var status = await PackageUpdate.ApplyAsync(client, release, config, roots, loadedSource, loadedVersion, Log, token, mode);
                if (status is not null)
                {
                    logger.Notification("[VSCN] {0}", status);
                    Notify(status);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                var message = $"{target.Name}更新检查失败：{ex.Message}";
                logger.Warning("[VSCN] {0}{1}{2}", message, Environment.NewLine, ex);
                if (config.NotifyOnFailure) Notify(message);
            }

            void Notify(string message)
            {
                if (api is not ICoreClientAPI client || token.IsCancellationRequested || client.IsShuttingDown) return;
                client.Event.EnqueueMainThreadTask(() =>
                {
                    if (!token.IsCancellationRequested && !client.IsShuttingDown) client.ShowChatMessage("[VSCN] " + message);
                }, "vscn-update-" + target.Id);
            }
        }
    }

    public override void Dispose()
    {
        stopping?.Cancel();
        stopping?.Dispose();
        base.Dispose();
    }
}
