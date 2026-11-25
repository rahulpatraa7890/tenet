using Tenet.Core.Processes;

namespace Tenet.Core.Git;

/// <summary>A git command line built by <see cref="GitCommandLine"/>, with its subcommand named for error messages.</summary>
internal sealed record GitInvocation(string Subcommand, ProcessRequest Request);
