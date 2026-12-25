using System.IO.Pipelines;
using ProductivityApp.Finance.Services;

namespace ProductivityApp.Finance.UnitTests.Services;

/// <summary>Reading what an address sends: whole, too large, or stopped midway.</summary>
public class DownloadBodyTests
{
    private static readonly byte[] Sent = [1, 2, 3, 4, 5];

    [Fact]
    public async Task ReadAsync_WholeContent_GivesIt()
    {
        using var response = new HttpResponseMessage { Content = new ByteArrayContent(Sent) };

        Assert.Equal(Sent, await DownloadBody.ReadAsync(response, 5, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReadAsync_SizeSaidLargerThanTheMost_GivesNone()
    {
        using var response = new HttpResponseMessage { Content = new ByteArrayContent(Sent) };

        Assert.Null(await DownloadBody.ReadAsync(response, 4, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReadAsync_AddressThatStopsSending_GivesUp()
    {
        var pipe = new Pipe();
        await pipe.Writer.WriteAsync(Sent, TestContext.Current.CancellationToken);
        using var response = new HttpResponseMessage { Content = new StreamContent(pipe.Reader.AsStream()) };

        await Assert.ThrowsAsync<TaskCanceledException>(() => DownloadBody.ReadAsync(response, 100, TestContext.Current.CancellationToken, TimeSpan.FromMilliseconds(100)));
    }
}
