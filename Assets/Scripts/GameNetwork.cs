// Penanganan pesan multiplayer LAN untuk Ukkazu Monster Hunter AR.
// Semua angka dikirim/dibaca dengan budaya invariant (titik desimal),
// supaya HP berbahasa Indonesia (koma desimal) tidak merusak parsing.
// Pesan rusak/kosong/asing diabaikan, tidak pernah membuat game crash.
using System.Globalization;
using UnityEngine;

namespace UkkazuMonsterAR
{
    public partial class Game
    {
        static bool TryF(string s, out float v) =>
            float.TryParse(s, NumberStyles.Float,
                CultureInfo.InvariantCulture, out v) &&
            !float.IsNaN(v) && !float.IsInfinity(v);

        static bool TryI(string s, out int v) =>
            int.TryParse(s, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out v);

        // Format angka untuk dikirim lewat jaringan (selalu titik desimal).
        static string N(float v) =>
            v.ToString("0.00", CultureInfo.InvariantCulture);
        static string N0(float v) =>
            v.ToString("0", CultureInfo.InvariantCulture);

        // Dipanggil LanNetwork untuk tiap baris pesan masuk (main thread).
        void HandleNetworkMessage(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            var parts = line.Split('|');
            switch (parts[0])
            {
                case "PEER_JOINED": // host: HP kedua masuk
                    if (IsHost && waitingForPeer) BeginMultiplayer();
                    break;

                case "START": // client: host menerima
                    if (IsClient && waitingForPeer) BeginMultiplayer();
                    break;

                case "REJECT": // mode host tidak cocok dengan yang dipilih
                    if (waitingForPeer)
                    {
                        string hostMode = parts.Length >= 2 && parts[1] == "versus"
                            ? "VERSUS" : "CO-OP";
                        BackToMenuWithInfo(
                            "Host sedang membuka mode " + hostMode +
                            ", sedangkan kamu memilih mode lain.\n" +
                            "Samakan dulu: satu HOST, satu JOIN, mode sama.");
                    }
                    break;

                case "NET_ERROR": // socket gagal dibuka (port dipakai dll)
                    netFailed = true;
                    if (waitingForPeer)
                        BackToMenuWithInfo(
                            "Jaringan LAN gagal dibuka di HP ini.\n" +
                            "Tutup aplikasi lain yang memakai jaringan lokal, " +
                            "lalu coba lagi. Pastikan Wi-Fi/hotspot menyala.");
                    break;

                case "MON": // client co-op: posisi monster dari host
                    if (Mode != GameMode.CoopClient || !Playing ||
                        parts.Length < 8) break;
                    {
                        if (!TryI(parts[1], out int id) ||
                            !TryI(parts[2], out int typeInt) ||
                            typeInt < 0 || typeInt > 3 ||
                            !TryF(parts[3], out float x) ||
                            !TryF(parts[4], out float y) ||
                            !TryF(parts[5], out float z) ||
                            !TryF(parts[6], out float hp) ||
                            !TryF(parts[7], out float maxHp)) break;
                        var pos = new Vector3(
                            Mathf.Clamp(x, -30f, 30f),
                            Mathf.Clamp(y, -2f, 6f),
                            Mathf.Clamp(z, -30f, 30f));
                        if (!monsters.TryGetValue(id, out var m))
                            m = SpawnMonster((MonsterType)typeInt, pos, id,
                                replica: true);
                        m.netTarget = pos;
                        m.hp = hp;
                        if (maxHp > 0f) m.maxHp = maxHp;
                        m.lastNetSeen = Time.time;
                        // Status aggro dari host (field opsional;
                        // pesan lama tanpa field ini tetap diterima).
                        if (parts.Length >= 11)
                        {
                            bool wasAggro = m.aggro;
                            m.aggro = parts[8] == "1";
                            m.aggroToPartner = parts[9] == "1";
                            m.searching = parts[10] == "1";
                            if (m.aggro && !wasAggro)
                                OnMonsterAggro(m, !m.aggroToPartner);
                        }
                    }
                    break;

                case "SCORE":
                    if (Mode == GameMode.CoopClient && parts.Length >= 3 &&
                        TryI(parts[1], out int sc) &&
                        TryI(parts[2], out int wv))
                    {
                        score = sc;
                        wave = wv;
                        RefreshHud();
                    }
                    break;

                case "HIT": // host co-op: client menembak monster
                    if (Mode == GameMode.CoopHost && Playing &&
                        parts.Length >= 4 &&
                        TryI(parts[1], out int hitId) &&
                        TryF(parts[2], out float dmg))
                    {
                        dmg = Mathf.Clamp(dmg, 0f, 300f);
                        if (monsters.TryGetValue(hitId, out var m) && m.hp > 0f)
                        {
                            bool head = parts[3] == "1";
                            // Ditembak kawan = ketemu: aggro ke kawan.
                            m.BecomeAggro(this, true, partnerPos);
                            m.hp -= dmg * (head ? 2f : 1f);
                            m.Flash();
                            if (m.hp <= 0f) KillMonster(m, head);
                        }
                    }
                    break;

                case "KILL": // client co-op: monster mati (resmi dari host)
                    if (Mode == GameMode.CoopClient && parts.Length >= 4 &&
                        TryI(parts[1], out int killId) &&
                        TryI(parts[2], out int killScore) &&
                        TryI(parts[3], out int killWave))
                    {
                        if (monsters.TryGetValue(killId, out var m))
                        {
                            Burst(m.transform.position + Vector3.up * 1.1f,
                                Color.yellow);
                            monsters.Remove(killId);
                            Destroy(m.gameObject);
                            kills++; // hanya sekali per monster
                            Play(killClip);
                        }
                        score = killScore;
                        wave = killWave;
                        RefreshHud();
                    }
                    break;

                case "PU": // client co-op: power-up jatuh (dari host)
                    if (Mode == GameMode.CoopClient && Playing &&
                        parts.Length >= 5 &&
                        TryI(parts[1], out int puId) &&
                        TryF(parts[3], out float puX) &&
                        TryF(parts[4], out float puZ))
                    {
                        string kind = parts[2];
                        if (kind == "medkit" || kind == "ammo" ||
                            kind == "bomb")
                            SpawnPowerUp(kind,
                                new Vector3(puX, 1.1f, puZ), puId);
                    }
                    break;

                case "PUGONE": // power-up sudah diambil (salah satu HP)
                    if (IsCoop && parts.Length >= 2 &&
                        TryI(parts[1], out int goneId))
                        RemovePowerUp(goneId);
                    break;

                case "PUCOLLECT": // host: client mengambil power-up
                    if (Mode == GameMode.CoopHost && parts.Length >= 2 &&
                        TryI(parts[1], out int colId))
                    {
                        RemovePowerUp(colId);
                        net.Send("PUGONE|" + colId);
                    }
                    break;

                case "PHP": // co-op: HP + status tumbang kawan
                    if (IsCoop && parts.Length >= 3 &&
                        TryF(parts[1], out float partnerHp))
                    {
                        partnerHpValue = Mathf.Clamp(partnerHp, 0f, 100f);
                        // Posisi virtual kawan (field opsional; pesan
                        // lama tanpa posisi tetap diterima).
                        if (parts.Length >= 5 &&
                            TryF(parts[3], out float px) &&
                            TryF(parts[4], out float pz))
                        {
                            partnerPos = new Vector3(
                                Mathf.Clamp(px, -8f, 8f), 1.6f,
                                Mathf.Clamp(pz, -8f, 8f));
                            partnerPosKnown = true;
                        }
                        if (parts.Length >= 6 &&
                            TryF(parts[5], out float partnerYaw))
                            partnerYawDeg = partnerYaw;
                        // Cadangan bila pesan DOWN/REVIVE hilang di UDP.
                        bool partnerIsDown = parts[2] == "1";
                        if (partnerIsDown && !partnerDowned && Playing)
                        {
                            partnerDowned = true;
                            ShowMessage("Kawan tumbang! Tekan REVIVE KAWAN!", 10f);
                        }
                        else if (!partnerIsDown && partnerDowned && !downed)
                            partnerDowned = false;
                        RefreshHud();
                    }
                    break;

                case "BREAK": // host: jeda antar-wave, client menunggu
                    if (Mode == GameMode.CoopClient && Playing)
                    {
                        waveBreak = true;
                        SpawnSafeZone();
                        breakText.text =
                            "WAVE BERSIH!\n\nIstirahat sebentar.\n" +
                            "Menunggu host menekan LANJUT...";
                        breakButton.gameObject.SetActive(false);
                        breakPanel.SetActive(true);
                        breakPanel.transform.SetAsLastSibling();
                    }
                    break;

                case "WAVE": // host lanjut wave berikutnya
                    if (Mode == GameMode.CoopClient && Playing)
                    {
                        waveBreak = false;
                        breakPanel.SetActive(false);
                        if (parts.Length >= 2 &&
                            TryI(parts[1], out int nextWave))
                            wave = nextWave;
                        ShowMessage("Wave " + wave + "!", 2.5f);
                        RefreshHud();
                    }
                    break;

                case "DOWN":
                    if (IsCoop && Playing && !partnerDowned)
                    {
                        partnerDowned = true;
                        ShowMessage("Kawan tumbang! Tekan REVIVE KAWAN!", 10f);
                        RefreshHud();
                    }
                    break;

                case "REVIVE":
                    if (IsCoop && Playing && downed)
                    {
                        downed = false;
                        downCount++; // batalkan timer tumbang yang berjalan
                        playerHp = 50f;
                        ShowMessage("Kamu di-revive kawan! HP 50", 3f);
                        RefreshHud();
                    }
                    break;

                case "POS": // versus: arah hadap + HP + ronde lawan
                    if (IsVersus && Playing && parts.Length >= 4 &&
                        TryF(parts[1], out float yawDelta) &&
                        TryF(parts[2], out float oppHp) &&
                        TryI(parts[3], out int posRound) &&
                        posRound == VersusRound)
                    {
                        opponentYawDelta = yawDelta;
                        opponentHp = Mathf.Clamp(oppHp, 0f, 100f);
                        // Status berlindung lawan (field opsional).
                        opponentCovering =
                            parts.Length >= 5 && parts[4] == "1";
                        RefreshHud();
                    }
                    break;

                case "VHIT": // versus: kita kena tembak lawan
                    // Format: VHIT|damage|ronde|arahHadapPenembak
                    // (field arah opsional; pesan lama tetap diterima).
                    if (IsVersus && Playing && parts.Length >= 3 &&
                        TryF(parts[1], out float vDmg) &&
                        TryI(parts[2], out int hitRound) &&
                        hitRound == VersusRound)
                    {
                        // Indikator arah: posisi avatar lawan relatif
                        // arah hadap kita (0=depan, +kanan, -kiri).
                        float? fromAngle = null;
                        if (opponentAvatar != null &&
                            PlayerCamera != null)
                        {
                            Vector3 to = opponentAvatar.transform.position -
                                PlayerCamera.transform.position;
                            float bearing = Mathf.Atan2(to.x, to.z) *
                                Mathf.Rad2Deg;
                            fromAngle = Mathf.DeltaAngle(
                                PlayerCamera.transform.eulerAngles.y,
                                bearing);
                        }
                        if (covering)
                        {
                            ShowMessage("TERBLOKIR lindunganmu!", 1.2f);
                            Play(hitClip);
                        }
                        else DamagePlayer(Mathf.Clamp(vDmg, 0f, 200f),
                            fromAngle);
                        RefreshHud();
                    }
                    break;

                case "VBLOCK": // tembakan kita terblokir / lawan terblokir
                    if (IsVersus && Playing)
                    {
                        ShowMessage(covering
                            ? "TERBLOKIR lindunganmu!"
                            : "Tembakan terblokir lindungan lawan", 1.2f);
                        Play(hitClip);
                    }
                    break;

                case "VROUND": // versus: lawan tumbang, ronde untuk kita
                    if (IsVersus && Playing && parts.Length >= 2 &&
                        TryI(parts[1], out int roundEnded) &&
                        roundEnded == VersusRound)
                    {
                        versusWins++;
                        VersusRoundEnd(true);
                    }
                    break;

                case "END": // co-op: kawan tidak ter-revive / menyerah
                    if (IsCoop && Playing)
                        GameOver("GAME OVER — kawan tumbang");
                    break;

                case "PEER_LEFT":
                    if (waitingForPeer)
                    {
                        BackToMenuWithInfo(
                            "Koneksi ke HP kawan terputus sebelum mulai.\n" +
                            "Pastikan Wi-Fi/hotspot yang sama, lalu coba lagi.");
                    }
                    else if (Playing)
                    {
                        GameOver(IsVersus
                            ? "Kawan terputus — kamu menang"
                            : "Kawan terputus");
                    }
                    break;
            }
        }
    }
}
