using Tenet.Cli.Init;
using Tenet.Core.Init;
using Tenet.Core.Repository;

namespace Tenet.Cli.Uninstall;

/// <summary>
/// <c>tenet uninstall</c> (SPEC.md §7.15; FR-20): reads what init created from <c>.tenet/installed.yml</c>, runs each
/// removal step in order, and ends by saying what it kept. The record lives in the repository, so it is trusted only
/// when <see cref="CommittedFileGuard"/> accepts it: git does not track it under any spelling (8.3 short names included)
/// and <c>.tenet</c> is not a submodule or nested repository, because a repository could commit one with every flag set
/// (T1.15 and T1.17 security reviews; SPEC.md §5.7, §7.15). A record that is tracked, cannot be checked or cannot be
/// read is reported, and then no file is deleted on its say; Tenet's lines and entries are still removed. The flag of
/// each item a step removed is cleared in a trusted record, so a later uninstall removes only what the latest init
/// created. Uninstall never opens a network connection (R-SEC-14).
/// </summary>
internal sealed class UninstallService(
    string repositoryRoot, CommittedFileGuard committedFiles, InstalledRecord installedRecord, IReadOnlyList<IUninstallStep> steps)
{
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

        // Only a trusted record lists anything, so an untrusted one is never rewritten (owner decision 2026-11-26).
        var removed = messages.SelectMany(message => message.Removed).Where(installed.Contains).Distinct().ToList();
        if (removed.Count > 0)
        {
            messages.Add(installedRecord.Clear(repositoryRoot, removed));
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
        var committed = await committedFiles.CheckAsync([InstalledRecord.Label], cancellationToken).ConfigureAwait(false);
        if (!committed.IsSuccess)
        {
            messages.Add(new InitMessage(InitOutcome.Refused, $"{InstalledRecord.Label} is not trusted: {committed.Error.Message} {NothingDeleted}"));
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
