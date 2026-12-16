using MakeMkv;

namespace TheDiscDb.UnitTests.MakeMkvTools;

public class MakeMkvJavaRuntimeTests
{
    private const string Version = "MSG:1005,0,1,\"MakeMKV v1.18.1 win(x64-release) started\",\"%1 started\",\"MakeMKV v1.18.1 win(x64-release)\"";
    private const string JavaFound = "MSG:3344,0,1,\"Using Java runtime from G:\\\\jdk\\\\bin\\\\java.exe\",\"Using Java runtime from %1\",\"G:\\\\jdk\\\\bin\\\\java.exe\"";
    private const string JavaMissing = "MSG:3345,131072,1,\"This disc requires Java runtime (JRE), but none was found.\",\"x %1\",\"http://www.makemkv.com/bdjava/\"";
    private const string JavaFailed = "MSG:4041,0,2,\"Failed to execute external program 'java' from location 'C:\\\\temp'\",\"Failed to execute external program '%1' from location '%2'\",\"java\",\"C:\\\\temp\"";
    private const string OtherProgramFailed = "MSG:4041,0,2,\"Failed to execute external program 'ffmpeg' from location 'C:\\\\temp'\",\"Failed to execute external program '%1' from location '%2'\",\"ffmpeg\",\"C:\\\\temp\"";

    [Test]
    [Arguments(new[] { Version, JavaFound }, MakeMkvJavaStatus.Ran)]
    [Arguments(new[] { JavaFound, JavaFailed }, MakeMkvJavaStatus.Failed)]
    [Arguments(new[] { JavaFound, OtherProgramFailed }, MakeMkvJavaStatus.Ran)]
    [Arguments(new[] { JavaMissing }, MakeMkvJavaStatus.Missing)]
    [Arguments(new[] { JavaFound, JavaMissing }, MakeMkvJavaStatus.Missing)]
    [Arguments(new[] { Version }, MakeMkvJavaStatus.NotReported)]
    [Arguments(new[] { "TINFO:0,16,0,\"00200.mpls\"" }, MakeMkvJavaStatus.Unknown)]
    public async Task Analyze_ClassifiesJavaRuntimeMessages(string[] lines, MakeMkvJavaStatus expected)
    {
        var result = MakeMkvJavaRuntime.Analyze(string.Join("\r\n", [.. lines, "TCOUNT:1"]));

        await Assert.That(result.Status).IsEqualTo(expected);
    }

    [Test]
    public async Task Analyze_ReportsUnescapedRuntimePath()
    {
        var result = MakeMkvJavaRuntime.Analyze($"{JavaFound}\n");

        await Assert.That(result.Runtime).IsEqualTo("G:\\jdk\\bin\\java.exe");
    }

    [Test]
    public async Task Analyze_FailedJavaLaunchByFullPath_IsFailed()
    {
        var result = MakeMkvJavaRuntime.Analyze(JavaFailed.Replace(",\"java\",", ",\"C:\\\\jdk\\\\bin\\\\java.exe\","));

        await Assert.That(result.Status).IsEqualTo(MakeMkvJavaStatus.Failed);
    }

    [Test]
    [Arguments(new[] { Version, Version }, "MakeMKV v1.18.1 win(x64-release) started")]
    [Arguments(new[] { Version, "MSG:1005,0,1,\"MakeMKV v1.17.7 started\",\"%1 started\",\"MakeMKV v1.17.7\"" }, null)]
    [Arguments(new[] { JavaFound }, null)]
    public async Task GetVersionBanner_ReturnsSingleDistinctBanner(string[] lines, string? expected)
    {
        await Assert.That(MakeMkvMessages.GetVersionBanner(string.Join("\n", lines))).IsEqualTo(expected);
    }
}
