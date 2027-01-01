using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace VscnLanguagePackUpdater;

public abstract class CompanionUpdateModSystem : ModSystem
{
    private readonly ManagedMod companion;
    private StartupPackages? startup;
    private CancellationTokenSource? stopping;

    private protected CompanionUpdateModSystem(ManagedMod companion) => this.companion = companion;

    public override double ExecuteOrder() => -11000;

    public override void StartPre(ICoreAPI api)
    {
        if (api is ICoreClientAPI { IsSinglePlayer: true } client)
        {
            StartupPackages.FinishSinglePlayer(client);
            return;
        }
        if (api is not ICoreServerAPI server) return;

        if (server.Server.IsDedicated)
        {
            // VS disables mismatched client versions of advertised universal mods, even when optional.
            Mod.Info!.Side = EnumAppSide.Server;
            if (AppContext.TryGetSwitch(UpdaterConstants.ServerStartupSwitch, out var handled) && handled) return;
        }

        // Both ZIPs contain this class, in separate assemblies. The API cache is shared per world.
        if (!api.ObjectCache.TryAdd(UpdaterConstants.ServerStartupSwitch, true)) return;
        startup = new StartupPackages();
        startup.Prepare(server);
    }

    public override void StartClientSide(ICoreClientAPI api)
    {
        if (api.IsSinglePlayer && StartupPackages.ShowSinglePlayerResults(api)) return;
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
            var loaded = api.ModLoader.GetMod(companion.Id);
            var loadedSource = loaded?.SourcePath;
            PackageVersion.TryParse(loaded?.Info?.Version, out var loadedVersion);
            _ = Task.Run(() => CheckAsync(companion, roots, loadedSource, loadedVersion), token);
        }, config.CheckDelayMilliseconds, permittedWhilePaused: true);

        async Task CheckAsync(ManagedMod target, string[] roots, string? loadedSource, PackageVersion? loadedVersion)
        {
            void Log(string message) => logger.Warning("[VSCN] {0}", message);
            try
            {
                using var client = new GitHubReleaseClient(TimeSpan.FromSeconds(config.HttpTimeoutSeconds), config, warn: Log);
                var release = await client.GetLatestReleaseAsync(target, token);
                var status = await PackageUpdate.ApplyAsync(client, release, config, roots, loadedSource, loadedVersion, Log, token);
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
                if (token.IsCancellationRequested || api.IsShuttingDown) return;
                api.Event.EnqueueMainThreadTask(() =>
                {
                    if (!token.IsCancellationRequested && !api.IsShuttingDown) api.ShowChatMessage("[VSCN] " + message);
                }, "vscn-update-" + target.Id);
            }
        }
    }

    public override void Dispose()
    {
        startup?.Dispose();
        stopping?.Cancel();
        stopping?.Dispose();
        base.Dispose();
    }
}
