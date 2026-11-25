using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Git;

/// <summary>A fake process runner that records every request and answers each with the same scripted result.</summary>
internal sealed class RecordingProcessRunner(Result<ProcessOutput> answer) : IProcessRunner
{
    public List<ProcessRequest> Requests { get; } = [];

    public Task<Result<ProcessOutput>> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(answer);
    }
}
