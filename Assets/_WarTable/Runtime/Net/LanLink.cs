using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Networking.Transport;
using Unity.Networking.Transport.Utilities;
using UnityEngine;

namespace WarTable.Net
{
    /// <summary>
    /// 12-15 局域网对战的传输层：Unity Transport + 可靠有序管线，一主一客一条连接。
    /// 收发的都是整条消息（byte[]，首字节是 <see cref="LanMsg"/> 类型）；发不出去（窗口满）先排队，下一帧再发。
    /// 纯 C# 类，可以在同一进程里开两个（自测用）。
    /// </summary>
    public sealed class LanLink : IDisposable
    {
        public const ushort GamePort = 47778;
        NetworkDriver driver;
        NetworkPipeline pipe;
        NetworkConnection conn;
        readonly bool host;
        readonly Queue<byte[]> pending = new();
        public readonly Queue<byte[]> Inbox = new();
        public bool Connected { get; private set; }
        public bool Failed { get; private set; }
        public string Error { get; private set; } = "";
        public bool IsHost => host;
        float connectStarted;

        LanLink(bool host)
        {
            this.host = host;
            var st = new NetworkSettings(Allocator.Temp);
            st.WithNetworkConfigParameters(connectTimeoutMS: 500, maxConnectAttempts: 12, disconnectTimeoutMS: 6000, heartbeatTimeoutMS: 500);
            st.WithReliableStageParameters(windowSize: 64);
            driver = NetworkDriver.Create(st);
            st.Dispose();
            pipe = driver.CreatePipeline(typeof(ReliableSequencedPipelineStage));
        }

        /// <summary>开主机：在 <see cref="GamePort"/> 上等一位客人。</summary>
        public static LanLink Host(ushort port = GamePort)
        {
            var l = new LanLink(true);
            if (l.driver.Bind(NetworkEndpoint.AnyIpv4.WithPort(port)) != 0) { l.Fail("端口被占用 " + port); return l; }
            l.driver.Listen();
            return l;
        }

        /// <summary>连到主机。</summary>
        public static LanLink Join(string ip, ushort port = GamePort)
        {
            var l = new LanLink(false);
            if (!NetworkEndpoint.TryParse(ip, port, out var ep)) { l.Fail("地址无效 " + ip); return l; }
            l.conn = l.driver.Connect(ep);
            l.connectStarted = Time.realtimeSinceStartup;
            return l;
        }

        void Fail(string why) { Failed = true; Error = why; Connected = false; Debug.LogWarning("[LAN] " + why); }

        public void Send(byte[] msg)
        {
            pending.Enqueue(msg);
            if (Connected) Flush();
        }

        public void Tick()
        {
            if (!driver.IsCreated || Failed) return;
            driver.ScheduleUpdate().Complete();
            if (host && !conn.IsCreated)
            {
                var c = driver.Accept();
                if (c.IsCreated) { conn = c; Connected = true; Debug.Log("[LAN] 客人已连上"); }
            }
            if (!conn.IsCreated) return;
            NetworkEvent.Type t;
            while ((t = driver.PopEventForConnection(conn, out var reader)) != NetworkEvent.Type.Empty)
            {
                if (t == NetworkEvent.Type.Connect) { Connected = true; Debug.Log("[LAN] 已连上主机"); }
                else if (t == NetworkEvent.Type.Data)
                {
                    while (reader.GetBytesRead() + 4 <= reader.Length)
                    {
                        int len = reader.ReadInt();
                        if (len <= 0 || reader.GetBytesRead() + len > reader.Length) break;
                        var buf = new byte[len];
                        reader.ReadBytes(new Span<byte>(buf));
                        Inbox.Enqueue(buf);
                    }
                }
                else if (t == NetworkEvent.Type.Disconnect)
                {
                    conn = default;
                    Fail(host ? "对手已断开" : (Connected ? "与主机断开" : "连不上主机"));
                    return;
                }
            }
            if (!host && !Connected && Time.realtimeSinceStartup - connectStarted > 8f) { Fail("连接超时"); return; }
            if (Connected) Flush();
        }

        void Flush()
        {
            while (pending.Count > 0)
            {
                var m = pending.Peek();
                if (driver.BeginSend(pipe, conn, out var w) != 0) return;   // 可靠窗口满：下一帧再发
                w.WriteInt(m.Length);
                w.WriteBytes(new Span<byte>(m));
                if (w.HasFailedWrites) { driver.AbortSend(w); Debug.LogWarning("[LAN] 消息过长 " + m.Length); pending.Dequeue(); continue; }
                if (driver.EndSend(w) < 0) return;
                pending.Dequeue();
            }
        }

        public void Dispose()
        {
            if (!driver.IsCreated) return;
            if (conn.IsCreated) { driver.Disconnect(conn); driver.ScheduleUpdate().Complete(); }
            driver.Dispose();
            Connected = false;
        }
    }

    /// <summary>消息类型（首字节）。两端版本必须一致：改格式就加 <see cref="Version"/>。</summary>
    public static class LanMsg
    {
        public const int Version = 1;
        public const byte Hello = 1, Blocks = 2, Ready = 3, Start = 4, Turn = 5, Hash = 6, Bye = 7;
    }
}
