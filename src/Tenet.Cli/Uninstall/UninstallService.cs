using Tenet.Cli.Init;
using Tenet.Core.Git;
using Tenet.Core.Init;

namespace Tenet.Cli.Uninstall;

/// <summary>
/// <c>tenet uninstall</c> (SPEC.md §7.15; FR-20): reads what init created from <c>.tenet/installed.yml</c>, runs each
/// removal step in order, and ends by saying what it kept. The record lives in the repository, so it is trusted only
/// when git does not track it and <c>.tenet</c> is not a submodule or nested repository: a repository could commit one
/// with every flag set (T1.15 and T1.17 security reviews). A record that
/// is tracked, cannot be checked or cannot be read is reported, and then no file is deleted on its say; Tenet's lines
/// and entries are still removed. Uninstall never opens a network connection (R-SEC-14).
/// </summary>
internal sealed class UninstallService(string repositoryRoot, IGitClient git, InstalledRecord installedRecord, IReadOnlyList<IUninstallStep> steps)
{
    private const string TenetFolder = ".tenet";

    /// <summary>Runs uninstall and returns its report.</summary>
    public async Task<IReadOnlyList<InitMessage>> RunAsync(CancellationToken cancellationToken)
    {
        var messages = new List<InitMessage>();
        var installed = await InstalledAsync(messages, cancellationToken).ConfigureAwait(false);
        var context = new UninstallContext(repositoryRoot, installed);
        foreach (var step in steps)
        {
            messages.AddRange(await step.RunAsync(context, cancellationToken).ConfigureAwait(false));
        }

        messages.Add(new InitMessage(
            InitOutcome.Note,
            "Kept .tenet/rules/, the repo config .tenet/config.yml, your user config, the .gitignore entries and the "
            + "`@AGENTS.md` line in CLAUDE.md. Run `tenet init` to set Tenet up again."));
        return messages;
    }

    private async Task<IReadOnlySet<InstalledItem>> InstalledAsync(List<InitMessage> messages, CancellationToken cancellationToken)
    {
        const string NothingDeleted = "Tenet deleted no file on its say; files tenet init created are kept.";
        var tracked = await git.IsTrackedAsync(InstalledRecord.Label, cancellationToken).ConfigureAwait(false);
        if (!tracked.IsSuccess)
        {
            messages.Add(new InitMessage(InitOutcome.Refused, $"Could not check whether git tracks {InstalledRecord.Label} ({tracked.Error.Message}). {NothingDeleted}"));
            return new HashSet<InstalledItem>();
        }

        if (tracked.Value)
        {
            messages.Add(new InitMessage(
                InitOutcome.Refused,
                $"git tracks {InstalledRecord.Label}, so it may come from someone else's commit rather than from tenet init on this machine. "
                + $"{NothingDeleted} Untrack it with `git rm --cached {InstalledRecord.Label}`."));
            return new HashSet<InstalledItem>();
        }

        // A submodule or nested repository at .tenet brings its own files, which git here does not count as tracked.
        var gitlink = await git.IsGitlinkAsync(TenetFolder, cancellationToken).ConfigureAwait(false);
        var nested = Path.Combine(repositoryRoot, TenetFolder, ".git");
        if (!gitlink.IsSuccess || gitlink.Value || Directory.Exists(nested) || File.Exists(nested))
        {
            messages.Add(new InitMessage(
                InitOutcome.Refused,
                $"{TenetFolder} is a submodule or nested repository"
                + (gitlink.IsSuccess ? "" : $" or could not be checked ({gitlink.Error.Message})")
                + $", so {InstalledRecord.Label} may come from someone else. {NothingDeleted}"));
            return new HashSet<InstalledItem>();
        }

        var read = installedRecord.Read(repositoryRoot);
        if (!read.IsSuccess)
        {
            messages.Add(new InitMessage(InitOutcome.Refused, $"{read.Error.Message} {NothingDeleted}"));
            return new HashSet<InstalledItem>();
        }

        return read.Value;
    }
}
