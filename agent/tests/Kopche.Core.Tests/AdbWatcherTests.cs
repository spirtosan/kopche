using Kopche.Core.Network;

namespace Kopche.Core.Tests;

public class AdbWatcherTests
{
    [Fact]
    public async Task Track_devices_frames_are_read_correctly_with_windows_line_endings()
    {
        // adb on Windows: length prefix counts "\n", but stdout turns it into "\r\n".
        var reader = new StringReader("00180123456789abcdef\tdevice\r\n0000");
        var len = new char[4];
        Assert.Equal(4, await AdbWatcher.ReadExactAsync(reader, len));
        var body = new char[Convert.ToInt32(new string(len), 16)];
        Assert.Equal(body.Length, await AdbWatcher.ReadExactAsync(reader, body));
        Assert.Equal("0123456789abcdef\tdevice\n", new string(body));
        Assert.Equal(4, await AdbWatcher.ReadExactAsync(reader, len));
        Assert.Equal("0000", new string(len));
    }
}
