namespace VscnLanguagePackUpdater;

internal static class ServerUpdates
{
    internal static readonly ManagedMod[] Targets = [ManagedMod.LanguagePack, ManagedMod.Updater];

    internal static async Task RunAsync(GitHubReleaseClient client, UpdaterConfig config, IReadOnlyCollection<string> roots,
        ISet<string> disabled, Action<string> log, Action<string> warn, CancellationToken token)
    {
        var targets = Targets.Where(target => !disabled.Contains(target.Id)).ToArray();
        if (!config.Enabled || targets.Length == 0) return;

        log("开始检查汉化包和更新器版本，完成后将扫描服务器模组。");
        var releases = await client.GetLatestReleasesAsync(targets, token);
        await Task.WhenAll(releases.Select(InstallAsync));

        async Task InstallAsync(GitHubRelease release)
        {
            try
            {
                var status = await PackageUpdate.ApplyAsync(client, release, config, roots, null, null, warn, token,
                    UpdateMode.ServerStartup, disabled);
                if (status is not null) log(status);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                warn($"{release.Mod.Name}更新失败：{ex.Message}");
            }
        }
    }
}
