using System.Text.Json;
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

    public override void StartClientSide(ICoreClientAPI api) => ScheduleUpdates(api, companion);

    public override void StartServerSide(ICoreServerAPI api)
    {
        if (!api.Server.IsDedicated) return;

        // VS disables mismatched client versions of advertised universal mods, even when optional.
        Mod.Info.Side = EnumAppSide.Server;

        // Both ZIPs include this system. Let the standalone updater handle both packages when present.
        if (companion == ManagedMod.Updater && api.ModLoader.IsModEnabled(ManagedMod.Updater.Id)) return;
        ScheduleUpdates(api, ManagedMod.LanguagePack, ManagedMod.Updater);
    }

    private void ScheduleUpdates(ICoreAPI api, params ManagedMod[] targets)
    {
        var server = api.Side == EnumAppSide.Server;
        UpdaterConfig config;
        try
        {
            try { config = api.LoadModConfig<UpdaterConfig>(UpdaterConstants.ConfigFileName) ?? new(); }
            catch when (!server) { config = new(); }
            config.Normalize();
            api.StoreModConfig(config, UpdaterConstants.ConfigFileName);
        }
        catch (Exception ex)
        {
            api.Logger.Warning("[VSCN] 无法读写更新配置 {0}，本次跳过检查：{1}", UpdaterConstants.ConfigFileName, ex.Message);
            return;
        }
        if (!config.Enabled) return;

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
                var status = await UpdatePackageAsync(client, release, config, roots, loadedSource, loadedVersion, Log, token, server);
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

    internal static async Task<string?> UpdatePackageAsync(GitHubReleaseClient client, GitHubRelease release, UpdaterConfig config,
        IEnumerable<string> searchPaths, string? loadedPath, PackageVersion? loadedVersion, Action<string> warn, CancellationToken token,
        bool server = false)
    {
        var target = release.Mod;
        var restart = server ? "下次启动服务器时生效。" : "请重启游戏生效。";
        var loadedDirectory = string.IsNullOrEmpty(loadedPath) ? null : Path.GetDirectoryName(loadedPath);
        var packages = InstalledPackage.Find(target, loadedDirectory is null ? searchPaths : searchPaths.Append(loadedDirectory));
        if (InstalledPackage.FromLoadedFile(loadedPath, loadedVersion) is { } loose) packages.Add(loose);
        var candidates = packages.OrderByDescending(item => item.Version)
            .ThenByDescending(item => InstalledPackage.Paths.Equals(item.Path, loadedPath));
        foreach (var current in candidates.TakeWhile(item => item.Version.CompareTo(release.Version) >= 0))
        {
            if (server && current.ClientOnly) continue;
            if (current.LoadedFileTime is null && !Directory.Exists(current.Path))
            {
                try { PackageInstaller.ValidatePackageZip(current.Path, target, current.Version); }
                catch (Exception ex) when (ex is InvalidDataException or IOException or JsonException or KeyNotFoundException or InvalidOperationException)
                {
                    warn($"本地模组校验失败 {current.Path}：{ex.Message}");
                    continue;
                }
            }
            if (config.DeleteOldPackages) InstalledPackage.RemoveOlder(target, packages, current, warn);
            if (loadedVersion is null || loadedVersion.CompareTo(current.Version) < 0)
                return $"已找到{target.Name} {current.Version}，{restart}";
            return config.NotifyWhenUpToDate ? $"{target.Name}已是最新版本 {current.Version}。" : null;
        }
        if (loadedVersion is not null && loadedVersion.CompareTo(release.Version) > 0)
            return config.NotifyWhenUpToDate ? $"{target.Name}已是最新版本 {loadedVersion}。" : null;

        var directory = loadedDirectory ?? Path.GetDirectoryName(candidates.FirstOrDefault()?.Path) ?? GamePaths.DataPathMods;
        Directory.CreateDirectory(directory);
        var destination = PackageInstaller.ResolvePackagePath(directory, target.FileName(config, release.Version));
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".download";
        try
        {
            await client.DownloadPackageAsync(release, temporary, token);
            if (server && InstalledPackage.ReadZip(temporary, target) is { ClientOnly: true })
                return $"{target.Name} {release.Version} 仅支持客户端，服务器已跳过该版本。";
            token.ThrowIfCancellationRequested();
            PackageInstaller.Install(temporary, destination, target, release.Version);
        }
        finally { File.Delete(temporary); }
        if (config.DeleteOldPackages)
            InstalledPackage.RemoveOlder(target, packages, new InstalledPackage(destination, release.Version), warn);
        return $"{target.Name} {release.Version} 已安装，{restart}";
    }

    public override void Dispose()
    {
        stopping?.Cancel();
        stopping?.Dispose();
        base.Dispose();
    }
}
