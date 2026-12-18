using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Diagnostics;

namespace WarTable.Net
{
    /// <summary>
    /// 局域网里找对手（不用输 IP）：两台都按了“联机”的设备互相喊话，听到对方就配对，IP 小的一方当主机。
    /// UDP 广播优先。部分头显收不到广播，延迟开启限速的同网段单播兜底。
    /// </summary>
    public sealed class LanDiscovery : IDisposable
    {
        public const int Port = 47777;
        const string Tag = "WTLAN";
        const int PollMs = 25;
        const int MaxReceives = 8;
        readonly string name;
        public readonly uint Nonce;
        volatile bool stopped;
        volatile string myIp, error;

        // 唯一发布点。主线程只读已完成的结果，不等网络、锁或后台线程退出。
        sealed class Peer
        {
            public readonly string Ip, Name;
            public readonly uint Nonce;
            public Peer(string ip, uint nonce, string name) { Ip = ip; Nonce = nonce; Name = name; }
        }
        volatile Peer peer;
        public string MyIp => myIp;
        public string Error => error ?? "";
        public (string ip, uint nonce, string name)? Found
        {
            get
            {
                var result = peer;
                if (result == null) return null;
                return (result.Ip, result.Nonce, result.Name);
            }
        }

        public LanDiscovery(string name)
        {
            this.name = (name ?? "Player").Replace("|", "/");
            Nonce = (uint)UnityEngine.Random.Range(1, int.MaxValue);
            try { new Thread(Search) { IsBackground = true, Name = "WT LAN discovery" }.Start(); }
            catch (Exception e) { error = e.Message; }
        }

        // Socket 只归搜索线程。每次搜索独立，取消后旧线程不能写入下一次搜索。
        void Search()
        {
            try
            {
                if (stopped) return;
                myIp = LocalIp();
                if (stopped) return;
                using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                socket.EnableBroadcast = true;
                socket.Blocking = false;
                socket.Bind(new IPEndPoint(IPAddress.Any, Port));

                var version = LanMsg.Version.ToString();
                var packet = Encoding.UTF8.GetBytes($"{Tag}|{version}|{Nonce}|{myIp}|{name}");
                var buffer = new byte[512];
                var broadcast = new IPEndPoint(IPAddress.Broadcast, Port);
                var addr = IPAddress.Parse(myIp).GetAddressBytes();
                byte self = addr[3];
                addr[3] = 255;
                var subnet = new IPEndPoint(new IPAddress(addr), Port);
                var clock = Stopwatch.StartNew();
                long nextPing = 0;
                int target = 1;
                EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                void Send(EndPoint endpoint)
                {
                    if (stopped) return;
                    try { socket.SendTo(packet, endpoint); }
                    catch (SocketException) { } // Wi-Fi 切换、广播受限或发送缓冲区满，等下次定时发送。
                }

                while (!stopped)
                {
                    long now = clock.ElapsedMilliseconds;
                    if (now >= nextPing)
                    {
                        nextPing = now + 500;
                        Send(broadcast);
                        Send(subnet);
                    }
                    // 一次最多补发一个地址。网络变慢时不追赶、不积压。
                    if (now >= 750 && myIp != "127.0.0.1")
                    {
                        if (target != self)
                        {
                            addr[3] = (byte)target;
                            Send(new IPEndPoint(new IPAddress(addr), Port));
                        }
                        target = target == 254 ? 1 : target + 1;
                    }
                    for (int i = 0; i < MaxReceives && !stopped && socket.Available > 0; i++)
                    {
                        int count;
                        try { count = socket.ReceiveFrom(buffer, ref from); }
                        catch (SocketException) { break; }
                        var parts = Encoding.UTF8.GetString(buffer, 0, count).Split('|');
                        if (parts.Length < 5 || parts[0] != Tag || parts[1] != version ||
                            !uint.TryParse(parts[2], out uint n) || n == Nonce) continue;
                        Send(from);
                        peer = new Peer(((IPEndPoint)from).Address.ToString(), n, parts[4]);
                        return;
                    }
                    Thread.Sleep(PollMs);
                }
            }
            catch (Exception e) { if (!stopped) error = e.Message; }
        }

        /// <summary>和找到的对手比：我当主机吗（IP 小的当主机；同 IP 比随机号）。</summary>
        public bool IAmHost()
        {
            if (!Found.HasValue) return false;
            uint a = IpNum(MyIp), b = IpNum(Found.Value.ip);
            return a != b ? a < b : Nonce < Found.Value.nonce;
        }

        static uint IpNum(string ip)
        {
            var p = ip.Split('.'); uint v = 0;
            if (p.Length != 4) return 0;
            foreach (var s in p) v = (v << 8) | (uint.TryParse(s, out var x) ? x & 0xff : 0);
            return v;
        }

        /// <summary>本机局域网 IP（UDP “连”一个外网地址取本地端点，不真发包）。</summary>
        public static string LocalIp()
        {
            try
            {
                using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                s.Connect(IPAddress.Parse("10.255.255.255"), 1);
                return ((IPEndPoint)s.LocalEndPoint).Address.ToString();
            }
            catch { }
            try
            {
                foreach (var a in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
                    if (a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)) return a.ToString();
            }
            catch { }
            return "127.0.0.1";
        }

        public void Dispose() => stopped = true;
    }
}
