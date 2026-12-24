# Ukkazu MonstAR

Game mobile AR tembak monster buatan **Ukkazu Studio**. Monster muncul di dunia nyata lewat kamera HP — arahkan HP, bidik, dan tembak sebelum mereka sampai ke kamu.

> Status: prototipe dalam pengembangan, belum dirilis. Belum ada tanggal rilis yang dijanjikan.

## Fitur

- **Single player wave** — monster datang bergelombang, makin lama makin sulit. Skor tertinggi tersimpan di HP.
- **Multiplayer lokal 2 HP** (Wi-Fi/hotspot yang sama, tanpa server online):
  - **Co-op** — lawan wave bersama, skor tim, bisa menghidupkan kawan yang tumbang.
  - **Versus** — saling tembak, menang 3 ronde. Tahan tombol **LINDUNG** untuk berlindung di balik penghalang virtual (stamina 3 detik, tidak bisa menembak selagi berlindung). Dinding asli belum melindungi — itu butuh ARCore occlusion fase berikutnya.
- **2 senjata** — pistol dan shotgun, lengkap dengan amunisi dan reload.
- **Power-up** — medkit, amunisi + damage x2, dan bom. Tembak untuk mengambilnya.
- **Headshot combo** — tembakan kepala memberi skor bonus beruntun.
- **Kamera + gyro** — latar kamera HP asli, arah pandang mengikuti gerakan HP. Tanpa gyro, seret layar untuk melihat sekeliling.
- **Kejar-kejaran + sembunyi** — monster aktif mengejar posisimu (Kilat zig-zag, Senja mengitari). Melangkah fisik terdeteksi accelerometer: maju mendekati monster, berbalik + melangkah untuk menjauh. Menjauh sampai keluar bidang pandang membuat monster kehilangan jejak dan mencari-cari; menembak membuatnya menemukanmu lagi. Lingkaran zona aman sesudah wave membuat monster melambat dan tidak menyerang sesaat.
- **Pengaturan tersimpan** — sensitivitas gyro/seret, ukuran tombol, mode kidal, getar/suara, deteksi langkah.
- **Tutorial + kartu keamanan** sekali tampil, dan **jeda antar-wave** untuk istirahat menurunkan HP.

## Monster

| Nama | Tipe | Sifat |
|---|---|---|
| **Guntur** si Raksasa Salju (Yeti) | Brute | Lambat, HP tebal |
| **Kilat** si Capit Cepat (Crab) | Runner | Cepat, bergerak zig-zag |
| **Senja** si Sayap Malam (Bat) | Flyer | Terbang, sulit dibidik |
| **Bara** si Naga Langit (Dragon) | Boss | Muncul tiap wave kelipatan 5, bawa pengawal |

Model monster dari pack [Quaternius](https://quaternius.com) berlisensi **CC0** (bebas dipakai, termasuk komersial). Rincian sumber dan bukti lisensi ada di [`LICENSE-ASET.md`](LICENSE-ASET.md).

## Cara Build (Unity)

Project ini dibuat dengan **Unity 6.7 (6000.7.1f1)**, target Android **landscape** (ala shooter mobile).

1. Install Unity 6.7 lewat Unity Hub, tambahkan modul **Android Build Support** (+ OpenJDK, Android SDK & NDK Tools).
2. Buka project ini dari Unity Hub (**Add project from disk**). Scene, UI, dan gameplay dibangun otomatis dari kode — tidak perlu menyusun apa pun manual.
3. Pastikan **Edit > Project Settings > Player > Other Settings > Active Input Handling** = **Input System Package (New)**. Mode "Both" tidak didukung Android.
4. Menu **Ukkazu > Siapkan Project Android** untuk mengatur package id, orientasi, dan izin.
5. Colok HP Android (USB debugging aktif), lalu **File > Build And Run**.

Panduan tes lengkap, termasuk daftar cek monster dan langkah tes 2 HP, ada di [`README-TES-LANGSUNG.md`](README-TES-LANGSUNG.md).

## Cara Main Multiplayer

Kedua HP harus berada di jaringan yang sama (Wi-Fi yang sama, atau satu HP jadi hotspot).

1. HP pertama: pilih mode **Co-op** atau **Versus**, lalu **HOST**. IP host tampil di layar tunggu.
2. HP kedua: pilih mode yang sama, lalu **JOIN**. Kalau pencarian otomatis tidak menemukan host (broadcast hotspot sering diblokir), masukkan IP host secara manual.
3. Co-op: hadap arah yang sama. Versus: saling berhadapan.

## Struktur Project

```
Assets/
  Scripts/
    UkkazuMonsterAR.cs   Gameplay utama (bootstrap, monster, senjata, UI)
    GameNetwork.cs       Pesan multiplayer co-op/versus
    LanNetwork.cs        Jaringan LAN UDP (discovery, heartbeat)
  Resources/Monsters/    Model FBX monster (Quaternius CC0)
  Editor/                Menu bantu build Android
Packages/                Package Unity (Input System, uGUI)
ProjectSettings/         Pengaturan project
```

## Catatan

- Deteksi lantai ARCore dan iklan (AdMob) belum masuk versi prototipe ini.
- Gerak maju-mundur memakai deteksi langkah accelerometer, bukan pelacakan posisi ARCore: arah langkah = arah hadap pandangan, dan sembunyi di balik dinding/furnitur asli belum bisa (butuh ARCore occlusion). Sembunyi saat ini = menjauh + memutus garis pandang virtual.
- Aset monster disimpan sebagai file git biasa (tanpa Git LFS).
