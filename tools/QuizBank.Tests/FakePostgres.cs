using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace QuizBank.Tests;

/// <summary>
/// A server that speaks just enough of PostgreSQL's protocol to answer every query with one text value, so a test can
/// be any version without having it installed.
/// </summary>
internal sealed class FakePostgres : IDisposable
{
    private const int ProtocolVersion3 = 3 << 16;

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly string _answer;

    public FakePostgres(string answer)
    {
        _answer = answer;
        _listener.Start();
        _ = ServeAsync();
    }

    // Without NoTypeLoading Npgsql first asks for the server's types, which this one doesn't have.
    public string ConnectionString =>
        $"Host=127.0.0.1;Port={((IPEndPoint)_listener.LocalEndpoint).Port};Username=quiz;Password=secret;" +
        "Pooling=false;Server Compatibility Mode=NoTypeLoading";

    public void Dispose() => _listener.Dispose();

    private async Task ServeAsync()
    {
        try
        {
            while (true)
            {
                using var client = await _listener.AcceptTcpClientAsync();
                await AnswerAsync(client.GetStream());
            }
        }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
        {
            // The client hung up, or the test is over.
        }
    }

    private async Task AnswerAsync(NetworkStream stream)
    {
        // A client may ask for encryption before it starts; N refuses.
        while (BinaryPrimitives.ReadInt32BigEndian(await ReadBodyAsync(stream)) != ProtocolVersion3) await stream.WriteAsync("N"u8.ToArray());
        await SendAsync(stream, 'R', Int32(0));
        await SendAsync(stream, 'S', Encoding.ASCII.GetBytes("server_version\0" + "15.4\0"));
        await SendAsync(stream, 'Z', "I"u8);

        while (true)
        {
            var type = new byte[1];
            if (await stream.ReadAtLeastAsync(type, 1, throwOnEndOfStream: false) == 0 || type[0] == 'X') return;
            await ReadBodyAsync(stream);
            if (type[0] != 'S') continue;

            // Everything a client pipelines before its Sync gets its answer at once.
            await SendAsync(stream, '1', []);
            await SendAsync(stream, '2', []);
            // One column named v, of type text (oid 25), in binary format, which for text is the same as text format.
            await SendAsync(stream, 'T', [0, 1, (byte)'v', 0, .. Int32(0), 0, 0, .. Int32(25), 255, 255, .. Int32(-1), 0, 1]);
            await SendAsync(stream, 'D', [0, 1, .. Int32(_answer.Length), .. Encoding.ASCII.GetBytes(_answer)]);
            await SendAsync(stream, 'C', "SELECT 1\0"u8);
            await SendAsync(stream, 'Z', "I"u8);
        }
    }

    private static async Task<byte[]> ReadBodyAsync(NetworkStream stream)
    {
        var length = new byte[4];
        await stream.ReadExactlyAsync(length);
        // The length counts itself.
        var body = new byte[BinaryPrimitives.ReadInt32BigEndian(length) - 4];
        await stream.ReadExactlyAsync(body);
        return body;
    }

    private static Task SendAsync(NetworkStream stream, char type, ReadOnlySpan<byte> body) =>
        stream.WriteAsync((byte[])[(byte)type, .. Int32(body.Length + 4), .. body]).AsTask();

    private static byte[] Int32(int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        return bytes;
    }
}
