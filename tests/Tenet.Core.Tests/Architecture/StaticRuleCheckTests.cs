using System.Diagnostics;
using System.Text.RegularExpressions;
using Tenet.Core.Tests.Git;

namespace Tenet.Core.Tests.Architecture;

/// <summary>
/// R-ARCH-9 and R-CODE-11 (PLAN.md T1.18): the repository's own build settings make a banned API or a culture-sensitive
/// call in <c>src/</c> fail the build, and let the one exempted class per abstraction use its API. The repository's
/// <c>.editorconfig</c>, <c>BannedSymbols.txt</c>, <c>global.json</c> and build props are copied, unchanged, into a
/// throw-away folder beside a probe project whose files each make one call; the probe is built offline (restore reads
/// only the local package cache) and the errors are read per file.
/// </summary>
public sealed partial class StaticRuleCheckTests
{
    private static readonly TimeSpan BuildTimeout = TimeSpan.FromMinutes(5);

    // The repository files the probe build uses, copied to the same relative paths.
    private static readonly string[] CopiedFiles =
    [
        ".editorconfig",
        "BannedSymbols.txt",
        "Directory.Build.props",
        "Directory.Packages.props",
        "global.json",
        "src/Directory.Build.props",
    ];

    private const string ProbeProject = """
        <Project Sdk="Microsoft.NET.Sdk">
          <ItemGroup>
            <Compile Include="../Tenet.Core/**/*.cs" />
            <Compile Include="../Tenet.Cli/**/*.cs" />
            <Compile Include="../Tenet.Agent/**/*.cs" />
            <PackageReference Include="Microsoft.Data.Sqlite" />
            <PackageReference Include="Microsoft.Extensions.Logging.Abstractions" />
          </ItemGroup>
        </Project>
        """;

    private const string AllowedCalls = """
        _ = "A".ToLowerInvariant();
        _ = string.Equals("a", "b", System.StringComparison.Ordinal);
        _ = string.Compare("a", "b", System.StringComparison.OrdinalIgnoreCase);
        _ = 1.5.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _ = System.DateTimeOffset.UnixEpoch;
        _ = new object().GetType().Name;
        _ = System.Diagnostics.Stopwatch.GetTimestamp();
        """;

    // Each probe file makes one call and names the diagnostics its build must report (empty: none at all).
    private static readonly (string File, string Call, string[] Expected)[] ProbeFiles =
    [
        // R-ARCH-4: process, clock, database and network I/O only through the one class behind each abstraction.
        ("src/Probe/ProcessStartStatic.cs", "_ = System.Diagnostics.Process.Start(\"git\");", ["RS0030"]),
        ("src/Probe/ProcessStartInfoOverload.cs", "_ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(\"git\"));", ["RS0030"]),
        ("src/Probe/ProcessStartArgumentList.cs", "_ = System.Diagnostics.Process.Start(\"git\", new[] { \"status\" });", ["RS0030"]),
        ("src/Probe/ProcessStartInstance.cs", "using var process = new System.Diagnostics.Process(); _ = process.Start();", ["RS0030"]),
        ("src/Probe/DateTimeNow.cs", "_ = System.DateTime.Now;", ["RS0030"]),
        ("src/Probe/DateTimeUtcNow.cs", "_ = System.DateTime.UtcNow;", ["RS0030"]),
        ("src/Probe/DateTimeToday.cs", "_ = System.DateTime.Today;", ["RS0030"]),
        ("src/Probe/DateTimeOffsetNow.cs", "_ = System.DateTimeOffset.Now;", ["RS0030"]),
        ("src/Probe/DateTimeOffsetUtcNow.cs", "_ = System.DateTimeOffset.UtcNow;", ["RS0030"]),
        ("src/Probe/SqliteConnectionNew.cs", "using var connection = new Microsoft.Data.Sqlite.SqliteConnection(\"Data Source=x\");", ["RS0030"]),
        ("src/Probe/SqliteConnectionNewEmpty.cs", "using var connection = new Microsoft.Data.Sqlite.SqliteConnection();", ["RS0030"]),
        ("src/Probe/ProcessStartArguments.cs", "_ = System.Diagnostics.Process.Start(\"git\", \"status\");", ["RS0030"]),
        ("src/Probe/ProcessStartSecureString.cs", "_ = System.Diagnostics.Process.Start(\"git\", \"user\", new System.Security.SecureString(), \"domain\");", ["CA1416", "RS0030"]),
        ("src/Probe/ProcessStartArgumentsSecureString.cs", "_ = System.Diagnostics.Process.Start(\"git\", \"status\", \"user\", new System.Security.SecureString(), \"domain\");", ["CA1416", "RS0030"]),
        ("src/Probe/HttpClientNew.cs", "using var client = new System.Net.Http.HttpClient();", ["RS0030"]),
        ("src/Probe/TcpClientNew.cs", "using var client = new System.Net.Sockets.TcpClient();", ["RS0030"]),
        ("src/Probe/UdpClientNew.cs", "using var client = new System.Net.Sockets.UdpClient();", ["RS0030"]),
        ("src/Probe/SocketNew.cs", "using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);", ["RS0030"]),
        ("src/Probe/SocketsHttpHandlerNew.cs", "using var handler = new System.Net.Http.SocketsHttpHandler();", ["RS0030"]),
        ("src/Probe/WebRequestType.cs", "_ = typeof(System.Net.WebRequest);", ["RS0030"]),
        ("src/Probe/HttpWebRequestType.cs", "_ = typeof(System.Net.HttpWebRequest);", ["RS0030"]),
        ("src/Probe/WebClientType.cs", "_ = typeof(System.Net.WebClient);", ["RS0030"]),

        // R-AOT-2: no reflection-based creation, type lookup by name or runtime code generation.
        ("src/Probe/TypeGetTypeName.cs", "_ = System.Type.GetType(\"System.String\");", ["RS0030"]),
        ("src/Probe/TypeGetType.cs", "_ = System.Type.GetType(\"System.String\", throwOnError: true);", ["RS0030"]),
        ("src/Probe/TypeGetTypeIgnoreCase.cs", "_ = System.Type.GetType(\"System.String\", throwOnError: true, ignoreCase: false);", ["RS0030"]),
        ("src/Probe/TypeGetTypeResolvers.cs", "_ = System.Type.GetType(\"System.String\", assemblyResolver: null, typeResolver: null);", ["RS0030"]),
        ("src/Probe/TypeGetTypeResolversThrow.cs", "_ = System.Type.GetType(\"System.String\", assemblyResolver: null, typeResolver: null, throwOnError: true);", ["RS0030"]),
        ("src/Probe/TypeGetTypeResolversIgnoreCase.cs", "_ = System.Type.GetType(\"System.String\", assemblyResolver: null, typeResolver: null, throwOnError: true, ignoreCase: false);", ["RS0030"]),
        ("src/Probe/TypeGetTypeFromProgId.cs", "_ = System.Type.GetTypeFromProgID(\"x\");", ["CA1416", "RS0030"]),
        ("src/Probe/TypeGetTypeFromProgIdThrow.cs", "_ = System.Type.GetTypeFromProgID(\"x\", throwOnError: true);", ["CA1416", "RS0030"]),
        ("src/Probe/TypeGetTypeFromProgIdServer.cs", "_ = System.Type.GetTypeFromProgID(\"x\", \"server\");", ["CA1416", "RS0030"]),
        ("src/Probe/TypeGetTypeFromProgIdServerThrow.cs", "_ = System.Type.GetTypeFromProgID(\"x\", \"server\", throwOnError: true);", ["CA1416", "RS0030"]),
        ("src/Probe/AssemblyGetType.cs", "_ = typeof(string).Assembly.GetType(\"System.String\");", ["IL2026", "RS0030"]),
        ("src/Probe/AssemblyGetTypeThrow.cs", "_ = typeof(string).Assembly.GetType(\"System.String\", throwOnError: true);", ["IL2026", "RS0030"]),
        ("src/Probe/AssemblyGetTypeIgnoreCase.cs", "_ = typeof(string).Assembly.GetType(\"System.String\", throwOnError: true, ignoreCase: false);", ["IL2026", "RS0030"]),
        ("src/Probe/ActivatorCreateInstance.cs", "_ = System.Activator.CreateInstance<System.Text.StringBuilder>();", ["RS0030"]),
        ("src/Probe/ExpressionCompile.cs", "System.Linq.Expressions.Expression<System.Func<int>> lambda = () => 1; _ = lambda.Compile();", ["RS0030"]),
        ("src/Probe/ExpressionCompileInterpreted.cs", "System.Linq.Expressions.Expression<System.Func<int>> lambda = () => 1; _ = lambda.Compile(preferInterpretation: true);", ["RS0030"]),
        ("src/Probe/ExpressionCompileDebugInfo.cs", "System.Linq.Expressions.Expression<System.Func<int>> lambda = () => 1; _ = lambda.Compile(debugInfoGenerator: null!);", ["RS0030"]),
        ("src/Probe/LambdaExpressionCompile.cs", "System.Linq.Expressions.LambdaExpression lambda = (System.Linq.Expressions.Expression<System.Func<int>>)(() => 1); _ = lambda.Compile();", ["RS0030"]),
        ("src/Probe/LambdaExpressionCompileInterpreted.cs", "System.Linq.Expressions.LambdaExpression lambda = (System.Linq.Expressions.Expression<System.Func<int>>)(() => 1); _ = lambda.Compile(preferInterpretation: true);", ["RS0030"]),
        ("src/Probe/LambdaExpressionCompileDebugInfo.cs", "System.Linq.Expressions.LambdaExpression lambda = (System.Linq.Expressions.Expression<System.Func<int>>)(() => 1); _ = lambda.Compile(debugInfoGenerator: null!);", ["RS0030"]),
        ("src/Probe/ReflectionEmit.cs", "_ = System.Reflection.Emit.OpCodes.Nop;", ["RS0030"]),

        // R-CODE-4: no blocking on a task.
        ("src/Probe/TaskResult.cs", "_ = System.Threading.Tasks.Task.FromResult(1).Result;", ["RS0030"]),
        ("src/Probe/ValueTaskResult.cs", "_ = new System.Threading.Tasks.ValueTask<int>(1).Result;", ["RS0030"]),
        ("src/Probe/TaskWait.cs", "System.Threading.Tasks.Task.CompletedTask.Wait();", ["RS0030"]),
        ("src/Probe/TaskWaitTimeout.cs", "_ = System.Threading.Tasks.Task.CompletedTask.Wait(1);", ["RS0030"]),
        ("src/Probe/TaskWaitTimeSpan.cs", "_ = System.Threading.Tasks.Task.CompletedTask.Wait(System.TimeSpan.Zero);", ["RS0030"]),
        ("src/Probe/TaskWaitToken.cs", "System.Threading.Tasks.Task.CompletedTask.Wait(System.Threading.CancellationToken.None);", ["RS0030"]),
        ("src/Probe/TaskWaitTimeoutToken.cs", "_ = System.Threading.Tasks.Task.CompletedTask.Wait(1, System.Threading.CancellationToken.None);", ["RS0030"]),
        ("src/Probe/TaskWaitTimeSpanToken.cs", "_ = System.Threading.Tasks.Task.CompletedTask.Wait(System.TimeSpan.Zero, System.Threading.CancellationToken.None);", ["RS0030"]),
        ("src/Probe/TaskWaitAll.cs", "System.Threading.Tasks.Task.WaitAll(new[] { System.Threading.Tasks.Task.CompletedTask });", ["RS0030"]),
        ("src/Probe/TaskWaitAllSpan.cs", "System.Threading.Tasks.Task.WaitAll(System.Threading.Tasks.Task.CompletedTask);", ["RS0030"]),
        ("src/Probe/TaskWaitAllEnumerable.cs", "System.Threading.Tasks.Task.WaitAll(new System.Collections.Generic.List<System.Threading.Tasks.Task>(), System.Threading.CancellationToken.None);", ["RS0030"]),
        ("src/Probe/TaskWaitAllTimeout.cs", "_ = System.Threading.Tasks.Task.WaitAll(new[] { System.Threading.Tasks.Task.CompletedTask }, 1);", ["RS0030"]),
        ("src/Probe/TaskWaitAllTimeoutToken.cs", "_ = System.Threading.Tasks.Task.WaitAll(new[] { System.Threading.Tasks.Task.CompletedTask }, 1, System.Threading.CancellationToken.None);", ["RS0030"]),
        ("src/Probe/TaskWaitAllToken.cs", "System.Threading.Tasks.Task.WaitAll(new[] { System.Threading.Tasks.Task.CompletedTask }, System.Threading.CancellationToken.None);", ["RS0030"]),
        ("src/Probe/TaskWaitAllTimeSpan.cs", "_ = System.Threading.Tasks.Task.WaitAll(new[] { System.Threading.Tasks.Task.CompletedTask }, System.TimeSpan.Zero);", ["RS0030"]),
        ("src/Probe/TaskWaitAny.cs", "_ = System.Threading.Tasks.Task.WaitAny(new[] { System.Threading.Tasks.Task.CompletedTask });", ["RS0030"]),
        ("src/Probe/TaskWaitAnyTimeout.cs", "_ = System.Threading.Tasks.Task.WaitAny(new[] { System.Threading.Tasks.Task.CompletedTask }, 1);", ["RS0030"]),
        ("src/Probe/TaskWaitAnyTimeoutToken.cs", "_ = System.Threading.Tasks.Task.WaitAny(new[] { System.Threading.Tasks.Task.CompletedTask }, 1, System.Threading.CancellationToken.None);", ["RS0030"]),
        ("src/Probe/TaskWaitAnyToken.cs", "_ = System.Threading.Tasks.Task.WaitAny(new[] { System.Threading.Tasks.Task.CompletedTask }, System.Threading.CancellationToken.None);", ["RS0030"]),
        ("src/Probe/TaskWaitAnyTimeSpan.cs", "_ = System.Threading.Tasks.Task.WaitAny(new[] { System.Threading.Tasks.Task.CompletedTask }, System.TimeSpan.Zero);", ["RS0030"]),

        // R-ERR-3: exit codes leave through Main only.
        ("src/Probe/EnvironmentExit.cs", "System.Environment.Exit(0);", ["RS0030"]),

        // R-SOLID-D: no service locator.
        ("src/Probe/ServiceProviderGetService.cs", "System.IServiceProvider services = null!; _ = services.GetService(typeof(string));", ["RS0030"]),
        ("src/Probe/ServiceProviderExtension.cs", "System.IServiceProvider services = null!; _ = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<string>(services);", ["RS0030"]),
        ("src/Probe/ServiceProviderKeyedExtension.cs", "System.IServiceProvider services = null!; _ = Microsoft.Extensions.DependencyInjection.ServiceProviderKeyedServiceExtensions.GetKeyedService<string>(services, \"key\");", ["RS0030"]),
        ("src/Probe/ActivatorUtilitiesType.cs", "_ = typeof(Microsoft.Extensions.DependencyInjection.ActivatorUtilities);", ["RS0030"]),

        // R-SEC-17 (owner decision 2026-12-08, T1.19): files are written, moved and deleted only by GuardedFiles and
        // GuardedDeletions.
        ("src/Probe/RSec17/File_AppendAllBytes1.cs", "_ = (System.Action)(() => System.IO.File.AppendAllBytes(\"a\", new byte[1]));", ["RS0030"]),
        ("src/Probe/RSec17/File_AppendAllBytes2.cs", "_ = (System.Action)(() => System.IO.File.AppendAllBytes(\"a\", new System.ReadOnlySpan<byte>(new byte[1])));", ["RS0030"]),
        ("src/Probe/RSec17/File_AppendAllBytesAsync1.cs", "_ = (System.Action)(() => System.IO.File.AppendAllBytesAsync(\"a\", new byte[1], System.Threading.CancellationToken.None));", ["RS0030"]),
        ("src/Probe/RSec17/File_AppendAllBytesAsync2.cs", "_ = (System.Action)(() => System.IO.File.AppendAllBytesAsync(\"a\", new System.ReadOnlyMemory<byte>(new byte[1]), System.Threading.CancellationToken.None));", ["RS0030"]),
        ("src/Probe/RSec17/File_AppendAllLines1.cs", "_ = (System.Action)(() => System.IO.File.AppendAllLines(\"a\", new System.Collections.Generic.List<string>()));", ["RS0030"]),
        ("src/Probe/RSec17/File_AppendAllLines2.cs", "_ = (System.Action)(() => System.IO.File.AppendAllLines(\"a\", new System.Collections.Generic.List<string>(), System.Text.Encoding.UTF8));", ["RS0030"]),
        ("src/Probe/RSec17/File_AppendAllLinesAsync1.cs", "_ = (System.Action)(() => System.IO.File.AppendAllLinesAsync(\"a\", new System.Collections.Generic.List<string>(), System.Threading.CancellationToken.None));", ["RS0030"]),
        ("src/Probe/RSec17/File_AppendAllLinesAsync2.cs", "_ = (System.Action)(() => System.IO.File.AppendAllLinesAsync(\"a\", new System.Collections.Generic.List<string>(), System.Text.Encoding.UTF8, System.Threading.CancellationToken.None));", ["RS0030"]),
        ("src/Probe/RSec17/File_AppendAllText1.cs", "_ = (System.Action)(() => System.IO.File.AppendAllText(\"a\", \"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/File_AppendAllText2.cs", "_ = (System.Action)(() => System.IO.File.AppendAllText(\"a\", \"b\".AsSpan()));", ["RS0030"]),
        ("src/Probe/RSec17/File_AppendAllText3.cs", "_ = (System.Action)(() => System.IO.File.AppendAllText(\"a\", \"a\", System.Text.Encoding.UTF8));", ["RS0030"]),
        ("src/Probe/RSec17/File_AppendAllText4.cs", "_ = (System.Action)(() => System.IO.File.AppendAllText(\"a\", \"b\".AsSpan(), System.Text.Encoding.UTF8));", ["RS0030"]),
        ("src/Probe/RSec17/File_AppendAllTextAsync1.cs", "_ = (System.Action)(() => System.IO.File.AppendAllTextAsync(\"a\", \"a\", System.Threading.CancellationToken.None));", ["RS0030"]),
        ("src/Probe/RSec17/File_AppendAllTextAsync2.cs", "_ = (System.Action)(() => System.IO.File.AppendAllTextAsync(\"a\", \"b\".AsMemory(), System.Threading.CancellationToken.None));", ["RS0030"]),
        ("src/Probe/RSec17/File_AppendAllTextAsync3.cs", "_ = (System.Action)(() => System.IO.File.AppendAllTextAsync(\"a\", \"a\", System.Text.Encoding.UTF8, System.Threading.CancellationToken.None));", ["RS0030"]),
        ("src/Probe/RSec17/File_AppendAllTextAsync4.cs", "_ = (System.Action)(() => System.IO.File.AppendAllTextAsync(\"a\", \"b\".AsMemory(), System.Text.Encoding.UTF8, System.Threading.CancellationToken.None));", ["RS0030"]),
        ("src/Probe/RSec17/File_AppendText1.cs", "_ = (System.Action)(() => System.IO.File.AppendText(\"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/File_Copy1.cs", "_ = (System.Action)(() => System.IO.File.Copy(\"a\", \"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/File_Copy2.cs", "_ = (System.Action)(() => System.IO.File.Copy(\"a\", \"a\", true));", ["RS0030"]),
        ("src/Probe/RSec17/File_Create1.cs", "_ = (System.Action)(() => System.IO.File.Create(\"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/File_Create2.cs", "_ = (System.Action)(() => System.IO.File.Create(\"a\", 1));", ["RS0030"]),
        ("src/Probe/RSec17/File_Create3.cs", "_ = (System.Action)(() => System.IO.File.Create(\"a\", 1, System.IO.FileOptions.None));", ["RS0030"]),
        ("src/Probe/RSec17/File_CreateSymbolicLink1.cs", "_ = (System.Action)(() => System.IO.File.CreateSymbolicLink(\"a\", \"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/File_CreateText1.cs", "_ = (System.Action)(() => System.IO.File.CreateText(\"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/File_Delete1.cs", "_ = (System.Action)(() => System.IO.File.Delete(\"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/File_Move1.cs", "_ = (System.Action)(() => System.IO.File.Move(\"a\", \"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/File_Move2.cs", "_ = (System.Action)(() => System.IO.File.Move(\"a\", \"a\", true));", ["RS0030"]),
        ("src/Probe/RSec17/File_Open1.cs", "_ = (System.Action)(() => System.IO.File.Open(\"a\", (System.IO.FileStreamOptions)null!));", ["RS0030"]),
        ("src/Probe/RSec17/File_Open2.cs", "_ = (System.Action)(() => System.IO.File.Open(\"a\", System.IO.FileMode.Open));", ["RS0030"]),
        ("src/Probe/RSec17/File_Open3.cs", "_ = (System.Action)(() => System.IO.File.Open(\"a\", System.IO.FileMode.Open, System.IO.FileAccess.Read));", ["RS0030"]),
        ("src/Probe/RSec17/File_Open4.cs", "_ = (System.Action)(() => System.IO.File.Open(\"a\", System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read));", ["RS0030"]),
        ("src/Probe/RSec17/File_OpenHandle1.cs", "_ = (System.Action)(() => System.IO.File.OpenHandle(\"a\", System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read, System.IO.FileOptions.None, 0L));", ["RS0030"]),
        ("src/Probe/RSec17/File_OpenWrite1.cs", "_ = (System.Action)(() => System.IO.File.OpenWrite(\"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/File_Replace1.cs", "_ = (System.Action)(() => System.IO.File.Replace(\"a\", \"a\", \"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/File_Replace2.cs", "_ = (System.Action)(() => System.IO.File.Replace(\"a\", \"a\", \"a\", true));", ["RS0030"]),
        ("src/Probe/RSec17/File_SetAttributes1.cs", "_ = (System.Action)(() => System.IO.File.SetAttributes(\"a\", System.IO.FileAttributes.Normal));", ["RS0030"]),
        ("src/Probe/RSec17/File_SetAttributes2.cs", "_ = (System.Action)(() => System.IO.File.SetAttributes((Microsoft.Win32.SafeHandles.SafeFileHandle)null!, System.IO.FileAttributes.Normal));", ["RS0030"]),
        ("src/Probe/RSec17/File_SetUnixFileMode1.cs", "_ = (System.Action)(() => System.IO.File.SetUnixFileMode(\"a\", System.IO.UnixFileMode.UserRead));", ["CA1416", "RS0030"]),
        ("src/Probe/RSec17/File_SetUnixFileMode2.cs", "_ = (System.Action)(() => System.IO.File.SetUnixFileMode((Microsoft.Win32.SafeHandles.SafeFileHandle)null!, System.IO.UnixFileMode.UserRead));", ["CA1416", "RS0030"]),
        ("src/Probe/RSec17/File_WriteAllBytes1.cs", "_ = (System.Action)(() => System.IO.File.WriteAllBytes(\"a\", new byte[1]));", ["RS0030"]),
        ("src/Probe/RSec17/File_WriteAllBytes2.cs", "_ = (System.Action)(() => System.IO.File.WriteAllBytes(\"a\", new System.ReadOnlySpan<byte>(new byte[1])));", ["RS0030"]),
        ("src/Probe/RSec17/File_WriteAllBytesAsync1.cs", "_ = (System.Action)(() => System.IO.File.WriteAllBytesAsync(\"a\", new byte[1], System.Threading.CancellationToken.None));", ["RS0030"]),
        ("src/Probe/RSec17/File_WriteAllBytesAsync2.cs", "_ = (System.Action)(() => System.IO.File.WriteAllBytesAsync(\"a\", new System.ReadOnlyMemory<byte>(new byte[1]), System.Threading.CancellationToken.None));", ["RS0030"]),
        ("src/Probe/RSec17/File_WriteAllLines1.cs", "_ = (System.Action)(() => System.IO.File.WriteAllLines(\"a\", new[] { \"b\" }));", ["RS0030"]),
        ("src/Probe/RSec17/File_WriteAllLines2.cs", "_ = (System.Action)(() => System.IO.File.WriteAllLines(\"a\", new System.Collections.Generic.List<string>()));", ["RS0030"]),
        ("src/Probe/RSec17/File_WriteAllLines3.cs", "_ = (System.Action)(() => System.IO.File.WriteAllLines(\"a\", new[] { \"b\" }, System.Text.Encoding.UTF8));", ["RS0030"]),
        ("src/Probe/RSec17/File_WriteAllLines4.cs", "_ = (System.Action)(() => System.IO.File.WriteAllLines(\"a\", new System.Collections.Generic.List<string>(), System.Text.Encoding.UTF8));", ["RS0030"]),
        ("src/Probe/RSec17/File_WriteAllLinesAsync1.cs", "_ = (System.Action)(() => System.IO.File.WriteAllLinesAsync(\"a\", new System.Collections.Generic.List<string>(), System.Threading.CancellationToken.None));", ["RS0030"]),
        ("src/Probe/RSec17/File_WriteAllLinesAsync2.cs", "_ = (System.Action)(() => System.IO.File.WriteAllLinesAsync(\"a\", new System.Collections.Generic.List<string>(), System.Text.Encoding.UTF8, System.Threading.CancellationToken.None));", ["RS0030"]),
        ("src/Probe/RSec17/File_WriteAllText1.cs", "_ = (System.Action)(() => System.IO.File.WriteAllText(\"a\", \"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/File_WriteAllText2.cs", "_ = (System.Action)(() => System.IO.File.WriteAllText(\"a\", \"b\".AsSpan()));", ["RS0030"]),
        ("src/Probe/RSec17/File_WriteAllText3.cs", "_ = (System.Action)(() => System.IO.File.WriteAllText(\"a\", \"a\", System.Text.Encoding.UTF8));", ["RS0030"]),
        ("src/Probe/RSec17/File_WriteAllText4.cs", "_ = (System.Action)(() => System.IO.File.WriteAllText(\"a\", \"b\".AsSpan(), System.Text.Encoding.UTF8));", ["RS0030"]),
        ("src/Probe/RSec17/File_WriteAllTextAsync1.cs", "_ = (System.Action)(() => System.IO.File.WriteAllTextAsync(\"a\", \"a\", System.Threading.CancellationToken.None));", ["RS0030"]),
        ("src/Probe/RSec17/File_WriteAllTextAsync2.cs", "_ = (System.Action)(() => System.IO.File.WriteAllTextAsync(\"a\", \"b\".AsMemory(), System.Threading.CancellationToken.None));", ["RS0030"]),
        ("src/Probe/RSec17/File_WriteAllTextAsync3.cs", "_ = (System.Action)(() => System.IO.File.WriteAllTextAsync(\"a\", \"a\", System.Text.Encoding.UTF8, System.Threading.CancellationToken.None));", ["RS0030"]),
        ("src/Probe/RSec17/File_WriteAllTextAsync4.cs", "_ = (System.Action)(() => System.IO.File.WriteAllTextAsync(\"a\", \"b\".AsMemory(), System.Text.Encoding.UTF8, System.Threading.CancellationToken.None));", ["RS0030"]),
        ("src/Probe/RSec17/Directory_CreateDirectory1.cs", "_ = (System.Action)(() => System.IO.Directory.CreateDirectory(\"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/Directory_CreateDirectory2.cs", "_ = (System.Action)(() => System.IO.Directory.CreateDirectory(\"a\", System.IO.UnixFileMode.UserRead));", ["CA1416", "RS0030"]),
        ("src/Probe/RSec17/Directory_CreateSymbolicLink1.cs", "_ = (System.Action)(() => System.IO.Directory.CreateSymbolicLink(\"a\", \"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/Directory_CreateTempSubdirectory1.cs", "_ = (System.Action)(() => System.IO.Directory.CreateTempSubdirectory(\"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/Directory_Delete1.cs", "_ = (System.Action)(() => System.IO.Directory.Delete(\"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/Directory_Delete2.cs", "_ = (System.Action)(() => System.IO.Directory.Delete(\"a\", true));", ["RS0030"]),
        ("src/Probe/RSec17/Directory_Move1.cs", "_ = (System.Action)(() => System.IO.Directory.Move(\"a\", \"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/FileInfo_AppendText1.cs", "_ = (System.Action)(() => new System.IO.FileInfo(\"a\").AppendText());", ["RS0030"]),
        ("src/Probe/RSec17/FileInfo_CopyTo1.cs", "_ = (System.Action)(() => new System.IO.FileInfo(\"a\").CopyTo(\"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/FileInfo_CopyTo2.cs", "_ = (System.Action)(() => new System.IO.FileInfo(\"a\").CopyTo(\"a\", true));", ["RS0030"]),
        ("src/Probe/RSec17/FileInfo_Create1.cs", "_ = (System.Action)(() => new System.IO.FileInfo(\"a\").Create());", ["RS0030"]),
        ("src/Probe/RSec17/FileInfo_CreateText1.cs", "_ = (System.Action)(() => new System.IO.FileInfo(\"a\").CreateText());", ["RS0030"]),
        ("src/Probe/RSec17/FileInfo_Delete1.cs", "_ = (System.Action)(() => new System.IO.FileInfo(\"a\").Delete());", ["RS0030"]),
        ("src/Probe/RSec17/FileInfo_MoveTo1.cs", "_ = (System.Action)(() => new System.IO.FileInfo(\"a\").MoveTo(\"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/FileInfo_MoveTo2.cs", "_ = (System.Action)(() => new System.IO.FileInfo(\"a\").MoveTo(\"a\", true));", ["RS0030"]),
        ("src/Probe/RSec17/FileInfo_Open1.cs", "_ = (System.Action)(() => new System.IO.FileInfo(\"a\").Open((System.IO.FileStreamOptions)null!));", ["RS0030"]),
        ("src/Probe/RSec17/FileInfo_Open2.cs", "_ = (System.Action)(() => new System.IO.FileInfo(\"a\").Open(System.IO.FileMode.Open));", ["RS0030"]),
        ("src/Probe/RSec17/FileInfo_Open3.cs", "_ = (System.Action)(() => new System.IO.FileInfo(\"a\").Open(System.IO.FileMode.Open, System.IO.FileAccess.Read));", ["RS0030"]),
        ("src/Probe/RSec17/FileInfo_Open4.cs", "_ = (System.Action)(() => new System.IO.FileInfo(\"a\").Open(System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read));", ["RS0030"]),
        ("src/Probe/RSec17/FileInfo_OpenWrite1.cs", "_ = (System.Action)(() => new System.IO.FileInfo(\"a\").OpenWrite());", ["RS0030"]),
        ("src/Probe/RSec17/FileInfo_Replace1.cs", "_ = (System.Action)(() => new System.IO.FileInfo(\"a\").Replace(\"a\", \"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/FileInfo_Replace2.cs", "_ = (System.Action)(() => new System.IO.FileInfo(\"a\").Replace(\"a\", \"a\", true));", ["RS0030"]),
        ("src/Probe/RSec17/DirectoryInfo_Create1.cs", "_ = (System.Action)(() => new System.IO.DirectoryInfo(\"a\").Create());", ["RS0030"]),
        ("src/Probe/RSec17/DirectoryInfo_CreateSubdirectory1.cs", "_ = (System.Action)(() => new System.IO.DirectoryInfo(\"a\").CreateSubdirectory(\"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/DirectoryInfo_Delete1.cs", "_ = (System.Action)(() => new System.IO.DirectoryInfo(\"a\").Delete());", ["RS0030"]),
        ("src/Probe/RSec17/DirectoryInfo_Delete2.cs", "_ = (System.Action)(() => new System.IO.DirectoryInfo(\"a\").Delete(true));", ["RS0030"]),
        ("src/Probe/RSec17/DirectoryInfo_MoveTo1.cs", "_ = (System.Action)(() => new System.IO.DirectoryInfo(\"a\").MoveTo(\"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/FileSystemInfo_CreateAsSymbolicLink1.cs", "_ = (System.Action)(() => ((System.IO.FileSystemInfo)new System.IO.FileInfo(\"a\")).CreateAsSymbolicLink(\"a\"));", ["RS0030"]),
        ("src/Probe/RSec17/FileSystemInfo_Delete1.cs", "_ = (System.Action)(() => ((System.IO.FileSystemInfo)new System.IO.FileInfo(\"a\")).Delete());", ["RS0030"]),
        ("src/Probe/RSec17/StreamWriter_New1.cs", "_ = new System.IO.StreamWriter(\"a\");", ["RS0030"]),
        ("src/Probe/RSec17/StreamWriter_New2.cs", "_ = new System.IO.StreamWriter(\"a\", true);", ["RS0030"]),
        ("src/Probe/RSec17/StreamWriter_New3.cs", "_ = new System.IO.StreamWriter(\"a\", true, System.Text.Encoding.UTF8);", ["RS0030"]),
        ("src/Probe/RSec17/StreamWriter_New4.cs", "_ = new System.IO.StreamWriter(\"a\", true, System.Text.Encoding.UTF8, 1);", ["RS0030"]),
        ("src/Probe/RSec17/StreamWriter_New5.cs", "_ = new System.IO.StreamWriter(\"a\", (System.IO.FileStreamOptions)null!);", ["RS0030"]),
        ("src/Probe/RSec17/StreamWriter_New6.cs", "_ = new System.IO.StreamWriter(\"a\", System.Text.Encoding.UTF8, (System.IO.FileStreamOptions)null!);", ["RS0030"]),
        ("src/Probe/RSec17/FileStream_New1.cs", "_ = new System.IO.FileStream(\"a\", (System.IO.FileStreamOptions)null!);", ["RS0030"]),
        ("src/Probe/RSec17/FileStreamOptions_Type1.cs", "_ = typeof(System.IO.FileStreamOptions);", ["RS0030"]),
        ("src/Probe/RSec17/RandomAccess_Type1.cs", "_ = typeof(System.IO.RandomAccess);", ["RS0030"]),
        ("src/Probe/RSec17/FileStream_New2.cs", "_ = new System.IO.FileStream(\"a\", System.IO.FileMode.Open);", ["RS0030"]),
        ("src/Probe/RSec17/Path_GetTempFileName1.cs", "_ = (System.Action)(() => System.IO.Path.GetTempFileName());", ["RS0030"]),

        // R-CODE-11: culture-sensitive calls.
        ("src/Probe/ToLowerCurrentCulture.cs", "_ = \"A\".ToLower();", ["CA1304", "CA1311"]),
        ("src/Probe/FormatCurrentCulture.cs", "_ = string.Format(\"{0}\", 1.5);", ["CA1305"]),
        ("src/Probe/EqualsInvariantCulture.cs", "_ = string.Equals(\"a\", \"b\", System.StringComparison.InvariantCulture);", ["CA1309"]),
        ("src/Probe/CompareCurrentCulture.cs", "_ = string.Compare(\"a\", \"b\");", ["CA1309", "CA1310"]),
        ("src/Probe/StartsWithCurrentCulture.cs", "_ = \"a\".StartsWith(\"b\");", ["CA1310"]),

        // The one exempted class behind each abstraction may use its API (exemption by file entry in .editorconfig).
        ("src/Tenet.Core/Processes/SystemProcessRunner.cs", "using var process = new System.Diagnostics.Process(); _ = process.Start();", []),
        ("src/Tenet.Core/Time/SystemClock.cs", "_ = System.DateTimeOffset.UtcNow;", []),
        ("src/Tenet.Core/Storage/SqliteConnectionFactory.cs", "using var connection = new Microsoft.Data.Sqlite.SqliteConnection(\"Data Source=x\");", []),
        ("src/Tenet.Agent/Llm/LlmHttpClientFactory.cs", "using var client = new System.Net.Http.HttpClient(new System.Net.Http.SocketsHttpHandler());", []),
        ("src/Tenet.Cli/Init/GuardedFiles.cs", "System.IO.File.Move(\"a\", \"b\", overwrite: true);", []),
        ("src/Tenet.Cli/Init/GuardedDeletions.cs", "System.IO.File.Delete(\"a\");", []),

        // The allowed forms do not fail the build.
        ("src/Probe/Allowed.cs", AllowedCalls, []),
    ];

    // One build for all probes: built once, on first use, and shared by every theory row.
    private static readonly Lazy<Task<Dictionary<string, string[]>>> ProbeBuildErrors = new(BuildProbeAsync);

    /// <summary>One row per probe file: its path and the diagnostics its build must report.</summary>
    public static TheoryData<string, string[]> Probes()
    {
        var rows = new TheoryData<string, string[]>();
        foreach (var (file, _, expected) in ProbeFiles)
        {
            rows.Add(file, expected);
        }

        return rows;
    }

    [Theory]
    [MemberData(nameof(Probes))]
    public async Task RArch9_RCode11_ProbeBuild_ReportsExactlyTheExpectedErrors(string file, string[] expected)
    {
        var errors = await ProbeBuildErrors.Value;

        var reported = errors.TryGetValue(file, out var ids) ? ids : [];
        Assert.Equal(expected.Order(StringComparer.Ordinal), reported.Order(StringComparer.Ordinal));
    }

    // R-SEC-17 (review of T1.19): every R-SEC-17 entry of BannedSymbols.txt has its own probe, named after the entry's type
    // and member and numbered per overload, and there is no R-SEC-17 probe without an entry.
    [Fact]
    public void RSec17_EveryBannedEntry_HasItsOwnProbe()
    {
        var entries = File.ReadLines(Path.Combine(RepositoryRoot.Find(), "BannedSymbols.txt"))
            .Where(line => !line.StartsWith('#') && line.Contains(";R-SEC-17:", StringComparison.Ordinal))
            .Select(line => ProbeKey(line[..line.IndexOf(';', StringComparison.Ordinal)]))
            .ToList();
        var expected = entries
            .GroupBy(key => key, StringComparer.Ordinal)
            .SelectMany(group => Enumerable.Range(1, group.Count()).Select(number => $"src/Probe/RSec17/{group.Key}{number}.cs"))
            .Order(StringComparer.Ordinal);
        var probes = ProbeFiles
            .Where(probe => probe.File.StartsWith("src/Probe/RSec17/", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(entries);
        Assert.Equal(expected, probes.Select(probe => probe.File).Order(StringComparer.Ordinal));
        Assert.All(probes, probe => Assert.Contains("RS0030", probe.Expected));
    }

    // "M:System.IO.File.Move(System.String,System.String)" is "File_Move"; a constructor is "New", a type is "Type".
    private static string ProbeKey(string id)
    {
        var name = id.Split('(')[0][2..].Split('.');
        return id.StartsWith("T:", StringComparison.Ordinal)
            ? name[^1] + "_Type"
            : name[^2] + "_" + (name[^1] == "#ctor" ? "New" : name[^1]);
    }

    [Fact]
    public void RArch9_BannedSymbols_IsWiredIntoEverySourceProject()
    {
        var props = File.ReadAllText(Path.Combine(RepositoryRoot.Find(), "src/Directory.Build.props"));

        Assert.Contains("<PackageReference Include=\"Microsoft.CodeAnalysis.BannedApiAnalyzers\" PrivateAssets=\"all\" />", props, StringComparison.Ordinal);
        Assert.Contains("BannedSymbols.txt", props, StringComparison.Ordinal);
    }

    // The compiler may report a probe file under another spelling of the temp folder (macOS: /var is a link to
    // /private/var), so a reported path is read from the probe folder's own name onwards.
    [Theory]
    [InlineData("/private/var/folders/ab/T/tenet-banned-probe-x1/src/Probe/A.cs(3,5): error RS0030: banned")]
    [InlineData("/var/folders/ab/T/tenet-banned-probe-x1/src/Probe/A.cs(3,5): error RS0030: banned [/var/p.csproj]")]
    [InlineData(@"C:\Users\me\AppData\Local\Temp\tenet-banned-probe-x1\src\Probe\A.cs(3,5): error RS0030: banned")]
    [InlineData("  /tmp/tenet-banned-probe-x1/src/Probe/A.cs(3,5): error RS0030: banned")]
    public void ReportedPaths_AreReadBelowTheProbeFolder(string line)
    {
        var errors = ParseErrors("tenet-banned-probe-x1", line + "\n");

        Assert.Equal(["RS0030"], Assert.Contains("src/Probe/A.cs", errors));
    }

    private static async Task<Dictionary<string, string[]>> BuildProbeAsync()
    {
        var root = RepositoryRoot.Find();
        var probe = new DirectoryInfo(WithoutLinks(Directory.CreateTempSubdirectory("tenet-banned-probe-").FullName));
        try
        {
            foreach (var file in CopiedFiles)
            {
                var target = Path.Combine(probe.FullName, file);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(Path.Combine(root, file), target);
            }

            var project = Path.Combine(probe.FullName, "src", "Probe", "Probe.csproj");
            Directory.CreateDirectory(Path.GetDirectoryName(project)!);
            await File.WriteAllTextAsync(project, ProbeProject);
            foreach (var (file, call, _) in ProbeFiles)
            {
                var path = Path.Combine(probe.FullName, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllTextAsync(path, ProbeSource(file, call));
            }

            var output = await RunBuildAsync(probe.FullName, project);
            return ParseErrors(probe.Name, output);
        }
        finally
        {
            await DeleteBestEffortAsync(probe);
        }
    }

    // The .editorconfig sections ("[src/**/*.cs]", one file per exemption) apply only when the compiler sees the source
    // files under the same folder spelling as the .editorconfig. On macOS the temp folder is under /var, a link to
    // /private/var, and the two spellings differ, so the probe is built under a path with every link resolved.
    private static string WithoutLinks(string path)
    {
        var full = Path.GetFullPath(path);
        var current = Path.GetPathRoot(full)!;
        foreach (var part in full[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if (new DirectoryInfo(current).ResolveLinkTarget(returnFinalTarget: true) is { } target)
            {
                current = Path.GetFullPath(target.FullName);
            }
        }

        return current;
    }

    // After a timeout the killed build may still hold files for a moment (Windows); cleanup retries and never throws,
    // so it cannot hide the test's own failure. A folder left behind is only temp-folder litter.
    private static async Task DeleteBestEffortAsync(DirectoryInfo folder)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                folder.Refresh();
                if (folder.Exists)
                {
                    folder.Delete(recursive: true);
                }

                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(200 * (attempt + 1)));
            }
        }
    }

    // Each probe file is its own class in its own namespace, so the files never clash.
    private static string ProbeSource(string file, string call)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        var space = "Probe." + file.Replace(".cs", "", StringComparison.Ordinal).Replace('/', '.');
        return $$"""
            namespace {{space}};

            internal static class {{name}}
            {
                internal static void Call()
                {
                    {{call}}
                }
            }

            """;
    }

    private static async Task<string> RunBuildAsync(string probeRoot, string project)
    {
        // Restore may read only the local package cache: an empty folder is the only source, and the audit (which would
        // download vulnerability data) and lock files are off for the probe.
        var emptySource = Directory.CreateDirectory(Path.Combine(probeRoot, "empty-source")).FullName;
        var startInfo = new ProcessStartInfo(DotnetHost())
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = probeRoot,
        };
        foreach (var arg in new[]
        {
            "build", project, "-nologo", "-v:q", "-nodeReuse:false", "--disable-build-servers",
            "-p:UseSharedCompilation=false", "-p:NuGetAudit=false", "-p:RestorePackagesWithLockFile=false",
            "-p:RestoreLockedMode=false", "-p:RestoreSources=" + emptySource,
        })
        {
            startInfo.ArgumentList.Add(arg);
        }

        // The build inherits nothing from the test run's own MSBuild; it never sends telemetry.
        foreach (var name in startInfo.Environment.Keys.Where(key => key.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            startInfo.Environment.Remove(name);
        }

        // Nor the throw-away git home of the test run: on Linux and macOS NuGet's package cache is under the real HOME.
        foreach (var (name, value) in IsolatedGitHome.OriginalEnvironment)
        {
            if (value is null)
            {
                startInfo.Environment.Remove(name);
            }
            else
            {
                startInfo.Environment[name] = value;
            }
        }

        startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        startInfo.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";

        using var timeout = new CancellationTokenSource(BuildTimeout);
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("dotnet did not start.");
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        var text = await output + await error;
        var restoreErrors = string.Join('\n', text.Split('\n').Where(line => line.Contains("error NU", StringComparison.Ordinal)).Distinct(StringComparer.Ordinal));
        Assert.True(restoreErrors.Length == 0, restoreErrors);
        return text;
    }

    // "<path>(<line>,<col>): error <id>: ..." per diagnostic; each file lists each id once.
    private static Dictionary<string, string[]> ParseErrors(string probeFolderName, string output) =>
        output.Split('\n')
            .Select(line => ErrorLine().Match(line.Trim()))
            .Where(match => match.Success)
            .Select(match => (
                File: BelowProbeFolder(probeFolderName, match.Groups["path"].Value),
                Id: match.Groups["id"].Value))
            .Distinct()
            .GroupBy(error => error.File, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(error => error.Id).ToArray(), StringComparer.Ordinal);

    // The part of a reported path after "/<probe folder>/", with forward slashes; the whole path when it is not there.
    private static string BelowProbeFolder(string probeFolderName, string reportedPath)
    {
        var path = reportedPath.Replace('\\', '/');
        var marker = "/" + probeFolderName + "/";
        var at = path.LastIndexOf(marker, StringComparison.Ordinal);
        return at < 0 ? path : path[(at + marker.Length)..];
    }

    private static string DotnetHost() =>
        Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host : "dotnet";

    [GeneratedRegex(@"^(?<path>.+?\.cs)\(\d+,\d+\): error (?<id>[A-Z]+\d+):")]
    private static partial Regex ErrorLine();
}
