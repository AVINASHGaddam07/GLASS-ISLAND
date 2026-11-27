using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GlassIsland
{
    internal sealed class MediaFrameServer : IDisposable
    {
        public const int Port = 47831;
        const int MaximumFrameBytes = 128 * 1024;
        const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
        readonly string _token;
        readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, Port);
        readonly SemaphoreSlim _sendGate = new SemaphoreSlim(1, 1);
        CancellationTokenSource _shutdown;
        WebSocket _client;
        volatile bool _captureEnabled;

        public event Action<byte[]> FrameReceived;

        public MediaFrameServer(string token)
        {
            _token = token ?? throw new ArgumentNullException(nameof(token));
        }

        public void Start()
        {
            if (_shutdown != null)
                return;

            _shutdown = new CancellationTokenSource();
            _listener.Start();
            _ = AcceptLoopAsync(_shutdown.Token);
        }

        public void SetCaptureEnabled(bool enabled)
        {
            if (_captureEnabled == enabled)
                return;

            _captureEnabled = enabled;
            _ = SendControlAsync(enabled ? "CAPTURE:ON" : "CAPTURE:OFF");
        }

        async Task AcceptLoopAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(cancellationToken);
                }
                catch (Exception ex) when (cancellationToken.IsCancellationRequested ||
                                           ex is SocketException ||
                                           ex is ObjectDisposedException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Media frame listener failed: {ex}");
                    continue;
                }

                _ = ProcessClientAsync(client, cancellationToken);
            }
        }

        async Task ProcessClientAsync(TcpClient client, CancellationToken cancellationToken)
        {
            WebSocket socket = null;
            try
            {
                NetworkStream stream = client.GetStream();
                string request;
                using (var handshakeTimeout =
                       CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    handshakeTimeout.CancelAfter(TimeSpan.FromSeconds(5));
                    request = await ReadHandshakeAsync(stream, handshakeTimeout.Token);
                }
                string acceptKey = ValidateHandshake(request);
                byte[] response = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 101 Switching Protocols\r\n" +
                    "Upgrade: websocket\r\n" +
                    "Connection: Upgrade\r\n" +
                    "Sec-WebSocket-Accept: " + acceptKey + "\r\n\r\n");
                await stream.WriteAsync(response, 0, response.Length, cancellationToken);
                socket = WebSocket.CreateFromStream(
                    stream, true, null, TimeSpan.FromSeconds(30));

                using (var authenticationTimeout =
                       CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    authenticationTimeout.CancelAfter(TimeSpan.FromSeconds(5));
                    byte[] authentication = await ReceiveMessageAsync(
                        socket, 256, authenticationTimeout.Token, true);
                    byte[] expected = Encoding.UTF8.GetBytes("AUTH:" + _token);
                    if (authentication == null ||
                        !CryptographicOperations.FixedTimeEquals(authentication, expected))
                    {
                        await socket.CloseAsync(WebSocketCloseStatus.PolicyViolation,
                            "Authentication failed", CancellationToken.None);
                        return;
                    }
                }

                WebSocket previous = Interlocked.Exchange(ref _client, socket);
                if (previous != null && previous != socket)
                {
                    try { previous.Abort(); } catch (ObjectDisposedException) { }
                }

                await SendControlAsync(_captureEnabled ? "CAPTURE:ON" : "CAPTURE:OFF");
                int receivedFrames = 0;
                while (!cancellationToken.IsCancellationRequested &&
                       socket.State == WebSocketState.Open)
                {
                    byte[] frame = await ReceiveMessageAsync(
                        socket, MaximumFrameBytes, cancellationToken);
                    if (frame == null)
                    {
                        if (socket.State == WebSocketState.CloseReceived)
                        {
                            await socket.CloseOutputAsync(
                                socket.CloseStatus ?? WebSocketCloseStatus.NormalClosure,
                                socket.CloseStatusDescription ?? "Connection closed",
                                CancellationToken.None);
                        }
                        break;
                    }

                    if (_captureEnabled && frame.Length > 0)
                    {
                        try { FrameReceived?.Invoke(frame); }
                        catch (Exception ex) { Debug.WriteLine($"Media frame callback failed: {ex}"); }
                        receivedFrames++;
                        if (receivedFrames % 15 == 0)
                            await SendControlAsync("FRAME_OK");
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (WebSocketException ex) { Debug.WriteLine($"Media frame connection ended: {ex.Message}"); }
            catch (SocketException ex) { Debug.WriteLine($"Media frame connection failed: {ex.Message}"); }
            catch (IOException ex) { Debug.WriteLine($"Media frame connection failed: {ex.Message}"); }
            catch (Exception ex) { Debug.WriteLine($"Media frame connection failed: {ex}"); }
            finally
            {
                if (socket != null)
                {
                    Interlocked.CompareExchange(ref _client, null, socket);
                    socket.Dispose();
                }
                client.Dispose();
            }
        }

        static async Task<string> ReadHandshakeAsync(
            NetworkStream stream, CancellationToken cancellationToken)
        {
            using (var buffer = new MemoryStream())
            {
                byte[] oneByte = new byte[1];
                while (buffer.Length < 8192)
                {
                    int read = await stream.ReadAsync(oneByte, 0, 1, cancellationToken);
                    if (read == 0)
                        throw new IOException("The WebSocket client closed during its handshake.");

                    buffer.WriteByte(oneByte[0]);
                    byte[] bytes = buffer.GetBuffer();
                    int length = (int)buffer.Length;
                    if (length >= 4 && bytes[length - 4] == '\r' &&
                        bytes[length - 3] == '\n' && bytes[length - 2] == '\r' &&
                        bytes[length - 1] == '\n')
                    {
                        return Encoding.ASCII.GetString(bytes, 0, length);
                    }
                }
            }

            throw new IOException("The WebSocket handshake exceeded its size limit.");
        }

        static string ValidateHandshake(string request)
        {
            string[] lines = request.Split(new[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0 || lines[0] != "GET / HTTP/1.1")
                throw new IOException("Unexpected WebSocket request path.");

            string webSocketKey = null;
            string origin = null;
            bool upgrade = false;
            bool connectionUpgrade = false;
            for (int index = 1; index < lines.Length; index++)
            {
                int separator = lines[index].IndexOf(':');
                if (separator <= 0)
                    continue;

                string name = lines[index].Substring(0, separator).Trim();
                string value = lines[index].Substring(separator + 1).Trim();
                if (name.Equals("Sec-WebSocket-Key", StringComparison.OrdinalIgnoreCase))
                    webSocketKey = value;
                else if (name.Equals("Origin", StringComparison.OrdinalIgnoreCase))
                    origin = value;
                else if (name.Equals("Upgrade", StringComparison.OrdinalIgnoreCase))
                    upgrade = value.Equals("websocket", StringComparison.OrdinalIgnoreCase);
                else if (name.Equals("Connection", StringComparison.OrdinalIgnoreCase))
                    connectionUpgrade = value.IndexOf("upgrade", StringComparison.OrdinalIgnoreCase) >= 0;
            }

            if (!upgrade || !connectionUpgrade || string.IsNullOrWhiteSpace(origin) ||
                !Uri.TryCreate(origin, UriKind.Absolute, out Uri originUri) ||
                originUri.Scheme != "chrome-extension" ||
                string.IsNullOrWhiteSpace(originUri.Host) ||
                !TryValidateWebSocketKey(webSocketKey))
                throw new IOException("The WebSocket handshake was not valid for the Brave extension.");

            byte[] digest = SHA1.HashData(Encoding.ASCII.GetBytes(webSocketKey + WebSocketGuid));
            return Convert.ToBase64String(digest);
        }

        static bool TryValidateWebSocketKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
                return false;
            try
            {
                return Convert.FromBase64String(key).Length == 16;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        static async Task<byte[]> ReceiveMessageAsync(
            WebSocket socket, int maximumBytes, CancellationToken cancellationToken,
            bool allowText = false)
        {
            byte[] buffer = new byte[8192];
            using (var message = new MemoryStream())
            {
                WebSocketMessageType messageType = WebSocketMessageType.Binary;
                while (true)
                {
                    WebSocketReceiveResult result = await socket.ReceiveAsync(
                        new ArraySegment<byte>(buffer), cancellationToken);
                    if (result.MessageType == WebSocketMessageType.Close)
                        return null;
                    if (message.Length + result.Count > maximumBytes)
                        throw new WebSocketException("The incoming WebSocket message exceeded its size limit.");

                    messageType = result.MessageType;
                    message.Write(buffer, 0, result.Count);
                    if (result.EndOfMessage)
                        break;
                }

                return messageType == WebSocketMessageType.Binary ||
                       (allowText && messageType == WebSocketMessageType.Text)
                    ? message.ToArray()
                    : null;
            }
        }

        async Task SendControlAsync(string message)
        {
            WebSocket socket = Volatile.Read(ref _client);
            if (socket == null || socket.State != WebSocketState.Open)
                return;

            await _sendGate.WaitAsync();
            try
            {
                if (socket.State == WebSocketState.Open)
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(message);
                    await socket.SendAsync(new ArraySegment<byte>(bytes),
                        WebSocketMessageType.Text, true, CancellationToken.None);
                }
            }
            catch (WebSocketException ex)
            {
                Debug.WriteLine($"Sending media capture state failed: {ex.Message}");
            }
            finally
            {
                _sendGate.Release();
            }
        }

        public void Dispose()
        {
            _shutdown?.Cancel();
            _listener.Stop();
            WebSocket socket = Interlocked.Exchange(ref _client, null);
            try { socket?.Abort(); } catch (ObjectDisposedException) { }
            _shutdown?.Dispose();
        }
    }
}
