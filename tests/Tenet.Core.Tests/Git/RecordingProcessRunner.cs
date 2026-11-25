using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Git;

/// <summary>A fake process runner that records every request and answers each with a scripted result.</summary>
internal sealed class RecordingProcessRunner(Func<ProcessRequest, Result<ProcessOutput>> answer) : IProcessRunner
{
    public RecordingProcessRunner(Result<ProcessOutput> answer)
        : this(_ => answer)
    {
    }

    public List<ProcessRequest> Requests { get; } = [];

    public Task<Result<ProcessOutput>> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(answer(request));
    }
}
