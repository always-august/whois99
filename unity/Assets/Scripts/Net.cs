// 게임 서버(Node)와의 WebSocket 연결. 수신은 백그라운드에서 받아 큐에 쌓고 메인 스레드가 꺼내 쓴다.
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

public class Net
{
    ClientWebSocket ws;
    readonly CancellationTokenSource cts = new CancellationTokenSource();
    public readonly ConcurrentQueue<string> Inbox = new ConcurrentQueue<string>();
    readonly ConcurrentQueue<string> outbox = new ConcurrentQueue<string>();
    readonly SemaphoreSlim signal = new SemaphoreSlim(0);
    public volatile bool Open, Closed;
    public volatile string Error;

    public void Connect(string url) { Task.Run(() => Run(url)); }

    async Task Run(string url)
    {
        try
        {
            ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri(url), cts.Token);
            Open = true;
            var send = Task.Run(SendLoop);
            var buf = new byte[1 << 16];
            var ms = new MemoryStream();
            while (ws.State == WebSocketState.Open)
            {
                var r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), cts.Token);
                if (r.MessageType == WebSocketMessageType.Close) break;
                ms.Write(buf, 0, r.Count);
                if (r.EndOfMessage)
                {
                    Inbox.Enqueue(Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
                    ms.SetLength(0);
                }
            }
        }
        catch (Exception e) { if (!cts.IsCancellationRequested) Error = e.Message; }
        Open = false; Closed = true;
    }

    async Task SendLoop()
    {
        try
        {
            while (!cts.IsCancellationRequested)
            {
                await signal.WaitAsync(cts.Token);
                while (outbox.TryDequeue(out var s))
                    await ws.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(s)), WebSocketMessageType.Text, true, cts.Token);
            }
        }
        catch (Exception) { }
    }

    public void Send(string json) { if (!Open) return; outbox.Enqueue(json); signal.Release(); }

    public void Close()
    {
        cts.Cancel();
        try { ws?.Abort(); } catch (Exception) { }
        Open = false; Closed = true;
    }
}
