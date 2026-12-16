using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

namespace WarTable.Net
{
    /// <summary>
    /// 局域网里找对手（不用输 IP）：两台都按了“联机”的设备互相喊话，听到对方就配对，IP 小的一方当主机。
    /// 喊话 = UDP 广播 + 对本网段 1–254 逐个单播（有些头显的 Wi-Fi 收不到广播，单播一定能收到）。
    /// </summary>
    public sealed class LanDiscovery : IDisposable
    {
        public const int Port = 47777;
        const string Tag = "WTLAN";
        UdpClient udp;
        public readonly string MyIp;
        public readonly uint Nonce;
        readonly string name;
        float nextPing, nextSweep;
        public string Error { get; private set; } = "";

        /// <summary>听到的对手（ip、随机号、名字）。</summary>
        public (string ip, uint nonce, string name)? Found { get; private set; }

        public LanDiscovery(string name)
        {
            this.name = (name ?? "Player").Replace("|", "/");
            MyIp = LocalIp();
            Nonce = (uint)UnityEngine.Random.Range(1, int.MaxValue);
            try
            {
                udp = new UdpClient { ExclusiveAddressUse = false };
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
                udp.EnableBroadcast = true;
            }
            catch (Exception e) { Error = "找对手端口打不开：" + e.Message; Debug.LogWarning("[LAN] " + Error); udp?.Close(); udp = null; }
        }

        byte[] Packet() => Encoding.UTF8.GetBytes($"{Tag}|{LanMsg.Version}|{Nonce}|{MyIp}|{name}");

        public void Tick(float now)
        {
            if (udp == null) return;
            try
            {
                if (now >= nextPing)
                {
                    nextPing = now + 0.5f;
                    var p = Packet();
                    udp.Send(p, p.Length, new IPEndPoint(IPAddress.Broadcast, Port));
                    var dot = MyIp.LastIndexOf('.');
                    if (dot > 0) udp.Send(p, p.Length, new IPEndPoint(IPAddress.Parse(MyIp.Substring(0, dot) + ".255"), Port));
                }
                if (now >= nextSweep)
                {
                    nextSweep = now + 2f;
                    var dot = MyIp.LastIndexOf('.');
                    if (dot > 0 && MyIp != "127.0.0.1")
                    {
                        var p = Packet(); string pre = MyIp.Substring(0, dot + 1);
                        for (int i = 1; i < 255; i++)
                        {
                            string ip = pre + i;
                            if (ip == MyIp) continue;
                            try { udp.Send(p, p.Length, new IPEndPoint(IPAddress.Parse(ip), Port)); } catch { }
                        }
                    }
                }
                while (udp.Available > 0)
                {
                    var from = new IPEndPoint(IPAddress.Any, 0);
                    var data = udp.Receive(ref from);
                    var parts = Encoding.UTF8.GetString(data).Split('|');
                    if (parts.Length < 5 || parts[0] != Tag || parts[1] != LanMsg.Version.ToString()) continue;
                    if (!uint.TryParse(parts[2], out var n) || n == Nonce) continue;
                    string ip = from.Address.ToString();
                    bool fresh = !Found.HasValue || Found.Value.nonce != n;
                    Found = (ip, n, parts[4]);
                    if (fresh)
                    {
                        Debug.Log($"[LAN] 找到对手 {parts[4]} @ {ip}");
                        var p = Packet(); udp.Send(p, p.Length, from);   // 回一声，让对方也立刻知道我
                    }
                }
            }
            catch (Exception e) { Error = e.Message; }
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
                s.Connect("10.255.255.255", 1);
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

        public void Dispose() { udp?.Close(); udp = null; }
    }
}
