// Multiplayer LAN sederhana via UDP (Wi-Fi / hotspot yang sama, tanpa server).
// Host mendengar di port 7777, client di 7778. Client mencari host dengan
// broadcast FIND, atau langsung ke IP yang diisi pemain (jalur manual ini
// penting karena broadcast sering diblokir hotspot HP).
//
// Jabat tangan memakai nonce sesi: JOIN|mode|nonce -> START|nonce.
// Host hanya menerima JOIN baru saat sedang menunggu (accepting); JOIN dari
// sesi lama (mis. HP kawan menekan MAIN LAGI duluan) diabaikan sampai host
// juga siap, jadi tidak ada yang mulai sendirian. Mode yang tidak cocok
// (host co-op, client versus) ditolak dengan REJECT|modeHost.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

namespace UkkazuMonsterAR
{
    public class LanNetwork : MonoBehaviour
    {
        public Action<string> OnMessage;

        const int HostPort = 7777;
        const int ClientPort = 7778;
        const float PeerTimeout = 8f;

        UdpClient udp;
        Thread recvThread;
        volatile bool running;
        bool isHost;
        bool accepting;           // host: sedang menunggu JOIN baru
        IPEndPoint peer;          // alamat lawan yang sudah terhubung
        string wantedMode = "";   // coop | versus
        string manualIp = "";
        string sessionNonce = ""; // nonce sesi kita (client) / sesi peer (host)
        float findTimer, heartbeatTimer, lastHeard;
        bool peerKnown;
        readonly ConcurrentQueue<string> inbox = new ConcurrentQueue<string>();

        public bool Connected => peerKnown;
        public bool IsHostSide => isHost;

        // Semua IPv4 lokal, yang mirip jaringan rumah/hotspot di depan.
        public static List<string> LocalIps()
        {
            var result = new List<string>();
            try
            {
                foreach (var ip in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
                {
                    if (ip.AddressFamily != AddressFamily.InterNetwork) continue;
                    string s = ip.ToString();
                    if (s.StartsWith("127.") || s.StartsWith("169.254.")) continue;
                    if (s.StartsWith("192.168.") || s.StartsWith("10.") ||
                        s.StartsWith("172."))
                        result.Insert(0, s);
                    else
                        result.Add(s);
                }
            }
            catch { }
            if (result.Count == 0) result.Add("?");
            return result;
        }

        public static string LocalIp() => LocalIps()[0];

        public void StartHost(string mode)
        {
            StopAll(sendBye: false);
            isHost = true;
            wantedMode = mode;
            accepting = true;
            Open(HostPort);
        }

        public void StartClient(string ip, string mode)
        {
            StopAll(sendBye: false);
            isHost = false;
            manualIp = (ip ?? "").Trim();
            wantedMode = mode;
            sessionNonce = Guid.NewGuid().ToString("N").Substring(0, 8);
            Open(ClientPort);
            findTimer = 0f;
        }

        void Open(int port)
        {
            try
            {
                udp = new UdpClient();
                udp.Client.SetSocketOption(
                    SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, port));
                udp.EnableBroadcast = true;
                running = true;
                peerKnown = false;
                peer = null;
                lastHeard = Time.time;
                var sock = udp;
                recvThread = new Thread(() => ReceiveLoop(sock))
                    { IsBackground = true };
                recvThread.Start();
            }
            catch (Exception e)
            {
                Debug.LogWarning("LAN gagal dibuka: " + e.Message);
                udp = null;
                running = false;
                OnMessage?.Invoke("NET_ERROR");
            }
        }

        // Tutup socket bersih. sendBye: beri tahu kawan supaya tidak menunggu
        // timeout 8 detik. Aman dipanggil berkali-kali / saat belum terbuka.
        public void StopAll(bool sendBye = true)
        {
            if (sendBye && peerKnown && peer != null)
            {
                RawSend("BYE", peer);
                RawSend("BYE", peer); // UDP bisa hilang; kirim dua kali
            }
            running = false;
            accepting = false;
            try { udp?.Close(); } catch { }
            udp = null;
            peer = null;
            peerKnown = false;
            sessionNonce = "";
            while (inbox.TryDequeue(out _)) { } // buang sisa sesi lama
        }

        void OnDestroy() => StopAll(sendBye: false);

        void ReceiveLoop(UdpClient sock)
        {
            var any = new IPEndPoint(IPAddress.Any, 0);
            while (running)
            {
                try
                {
                    byte[] data = sock.Receive(ref any);
                    if (data.Length == 0 || data.Length > 8192) continue;
                    string text = Encoding.UTF8.GetString(data);
                    // Sertakan alamat pengirim untuk pesan jabat tangan.
                    inbox.Enqueue(any.Address + "\t" + text);
                }
                catch
                {
                    if (!running) break;
                    Thread.Sleep(50); // jangan putar CPU saat socket error
                }
            }
        }

        void RawSend(string text, IPEndPoint target)
        {
            if (udp == null || target == null) return;
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(text);
                udp.Send(data, data.Length, target);
            }
            catch { }
        }

        public void Send(string text)
        {
            if (peerKnown && peer != null) RawSend(text, peer);
        }

        void PeerGone()
        {
            peerKnown = false;
            peer = null;
            accepting = false;
            OnMessage?.Invoke("PEER_LEFT");
        }

        void Update()
        {
            // --- pesan masuk (semua di main thread) ---
            while (inbox.TryDequeue(out string raw))
            {
                int tab = raw.IndexOf('\t');
                if (tab < 0) continue;
                string fromIp = raw.Substring(0, tab);
                if (!IPAddress.TryParse(fromIp, out var fromAddr)) continue;
                string text = raw.Substring(tab + 1);

                foreach (string line in text.Split('\n'))
                {
                    string msg = line.Trim();
                    if (msg.Length == 0) continue;
                    var parts = msg.Split('|');
                    string cmd = parts[0];

                    // Hanya dengarkan kawan yang sudah terhubung, kecuali
                    // pesan jabat tangan saat belum terhubung.
                    bool fromPeer = peer != null &&
                        peer.Address.Equals(fromAddr);
                    if (peerKnown && !fromPeer) continue;
                    if (fromPeer || !peerKnown) lastHeard = Time.time;

                    if (isHost)
                    {
                        if (cmd == "FIND" && parts.Length >= 2)
                        {
                            if (accepting)
                                RawSend(parts[1] == wantedMode
                                        ? "HELLO|" + wantedMode
                                        : "REJECT|" + wantedMode,
                                    new IPEndPoint(fromAddr, ClientPort));
                            continue;
                        }
                        if (cmd == "JOIN" && parts.Length >= 3)
                        {
                            var target = new IPEndPoint(fromAddr, ClientPort);
                            if (parts[1] != wantedMode)
                            {
                                RawSend("REJECT|" + wantedMode, target);
                                continue;
                            }
                            if (peerKnown && parts[2] == sessionNonce &&
                                fromPeer)
                            {
                                // JOIN ulang sesi yang sama (START hilang):
                                RawSend("START|" + sessionNonce, peer);
                                continue;
                            }
                            if (!accepting) continue; // sesi lama / lagi main
                            peer = target;
                            sessionNonce = parts[2];
                            peerKnown = true;
                            accepting = false;
                            lastHeard = Time.time;
                            RawSend("START|" + sessionNonce, peer);
                            OnMessage?.Invoke("PEER_JOINED");
                            continue;
                        }
                    }
                    else
                    {
                        if (cmd == "HELLO" && !peerKnown)
                        {
                            peer = new IPEndPoint(fromAddr, HostPort);
                            RawSend("JOIN|" + wantedMode + "|" + sessionNonce,
                                peer);
                            continue;
                        }
                        if (cmd == "REJECT" && !peerKnown)
                        {
                            OnMessage?.Invoke(msg);
                            continue;
                        }
                        if (cmd == "START" && parts.Length >= 2 &&
                            parts[1] == sessionNonce)
                        {
                            peer = new IPEndPoint(fromAddr, HostPort);
                            bool first = !peerKnown;
                            peerKnown = true;
                            lastHeard = Time.time;
                            if (first) OnMessage?.Invoke("START");
                            continue;
                        }
                    }

                    if (cmd == "PING") continue;
                    if (cmd == "BYE")
                    {
                        if (peerKnown && fromPeer) PeerGone();
                        continue;
                    }
                    // Pesan game hanya dari kawan yang sudah terhubung.
                    if (peerKnown && fromPeer) OnMessage?.Invoke(msg);
                }
            }

            if (udp == null) return;

            // --- client mencari host ---
            if (!isHost && !peerKnown)
            {
                findTimer -= Time.deltaTime;
                if (findTimer <= 0f)
                {
                    findTimer = 1f;
                    if (!string.IsNullOrEmpty(manualIp) &&
                        IPAddress.TryParse(manualIp, out var ip))
                    {
                        peer = new IPEndPoint(ip, HostPort);
                        RawSend("JOIN|" + wantedMode + "|" + sessionNonce,
                            peer);
                    }
                    else
                    {
                        // Broadcast umum + broadcast subnet lokal (hotspot
                        // kadang hanya meneruskan salah satunya).
                        RawSend("FIND|" + wantedMode,
                            new IPEndPoint(IPAddress.Broadcast, HostPort));
                        foreach (string s in LocalIps())
                        {
                            if (!IPAddress.TryParse(s, out var local)) continue;
                            byte[] b = local.GetAddressBytes();
                            b[3] = 255;
                            RawSend("FIND|" + wantedMode,
                                new IPEndPoint(new IPAddress(b), HostPort));
                        }
                    }
                }
            }

            // --- heartbeat + deteksi putus ---
            if (peerKnown && peer != null)
            {
                heartbeatTimer -= Time.deltaTime;
                if (heartbeatTimer <= 0f)
                {
                    heartbeatTimer = 1f;
                    RawSend("PING", peer);
                }
                if (Time.time - lastHeard > PeerTimeout)
                    PeerGone();
            }
        }
    }
}
