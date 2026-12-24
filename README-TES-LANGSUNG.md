# Ukkazu Monster Hunter AR — Siap Tes

Game-nya sudah lengkap dalam kode: **tidak perlu menyusun scene, prefab, atau UI manual.**
Bootstrap otomatis membuat kamera, menu, HUD, monster, senjata, dan gameplay.

## Isi game
- **Main Sendiri**: wave monster tanpa henti, makin sulit tiap wave.
- **Co-op 2 HP** (Wi-Fi/hotspot sama): satu HOST, satu JOIN, melawan wave bersama,
  skor tim, bisa revive kawan yang tumbang.
- **Versus 2 HP**: saling tembak avatar lawan, pertama menang 3 ronde.
- 4 monster model 3D Quaternius (CC0, gratis — bukti lisensi di `LICENSE-ASET.md`):
  - **Guntur** si Yeti (Brute: besar, HP tebal, lambat)
  - **Kilat** si Crab (Runner: cepat, zig-zag)
  - **Senja** si Bat (Flyer: terbang)
  - **Bara** si Dragon (**boss tiap wave kelipatan 5**: HP sangat tebal, skor 1000)
  - Kalau model gagal dimuat, game otomatis memakai monster prosedural berwarna
    (tidak crash).
- 2 senjata: Pistol + Shotgun, amunisi, reload, ganti senjata.
- Headshot combo, power-up (medkit / amunisi+damage x2 / bom), skor tertinggi tersimpan.
- Kamera HP jadi latar dunia nyata, arah pandang mengikuti gyro.
  Tanpa gyro: seret layar untuk melihat sekeliling.
- Suara efek + getaran, menu jeda, game over, main lagi.

## Cara tes (sekali setup)
1. Install **Unity Hub**, lalu **Unity 6.7 LTS (6000.7.1f1)** dengan modul
   **Android Build Support** (centang OpenJDK + Android SDK & NDK bawaan Unity).
2. Di Unity Hub: **Add > Add project from disk** > pilih folder `UkkazuMonsterAR-Unity` ini.
3. Buka project-nya. Tunggu Unity selesai import + unduh package (perlu internet sekali).
   FBX monster di `Assets/Resources/Monsters/` otomatis diimpor sebagai animasi
   Legacy oleh postprocessor editor, jadi klip Walk/Flying bisa jalan dari kode.
4. Buka scene `Assets/Scenes/Main.unity` (kalau belum terbuka).
5. Menu atas: **Ukkazu > Siapkan Project Android** (mengatur landscape, package id,
   izin internet, dan memaksa impor ulang FBX monster).
6. Colok HP Android (aktifkan **USB debugging**), lalu **File > Build And Run**.
   - Atau **Ukkazu > Build APK Tes** untuk membuat file APK, kirim ke HP, install manual.
7. Di HP: izinkan **kamera** saat diminta. Pilih **MAIN SENDIRI**, arahkan HP ke ruangan,
   monster datang dari segala arah — putar badan/HP untuk mencari mereka, tekan **TEMBAK**.

Tes cepat tanpa HP: tekan tombol **Play** di Unity Editor, seret mouse untuk melihat
sekeliling, klik tombol TEMBAK. (Kamera PC dipakai bila ada.)

### Yang perlu dicek soal monster baru saat tes pertama
- Monster tampil sebagai Yeti/Crab/Bat (bukan kapsul berwarna)? Kalau kapsul,
  model gagal dimuat — laporkan, ada fallback-nya.
- Ukurannya masuk akal (tidak raksasa/mungil), kakinya menapak, dan **menghadap
  ke kamu** (tidak membelakangi / terbalik)?
- Animasinya jalan (Yeti/Crab berjalan, Bat mengepak) atau diam seperti patung?
- Wave 5: boss **Bara** si Dragon muncul?
- Warna/teksturnya tampil (Yeti putih, Crab berwarna), tidak pink/magenta?

### Yang perlu dicek setelah perbaikan tembak/gyro/HUD (2026-12-24)
- Tembakan mengenai monster: ada garis peluru (tracer), monster berkedip
  merah, angka damage melayang, hitmarker X di crosshair (kuning saat kill),
  dan monster benar-benar mati setelah beberapa tembakan.
- Crosshair ring memerah + menyempit saat membidik monster.
- HUD baru: kompas arah di atas tengah (dengan penanda monster terdekat),
  bar HP di bawah tengah, amunisi besar kanan bawah, tombol TEMBAK bundar,
  slot senjata 1/2 kiri bawah bisa diketuk, kill feed kiri atas.
- Layar tidak lagi bikin pusing: pandangan halus saat HP digerakkan,
  horizon tetap datar, umpan kamera tidak miring/memanjang.

## Cara tes 2 HP (multiplayer)
Urutan penting: **host dulu, baru join.** Kedua HP harus di Wi-Fi yang sama,
atau satu HP jadi hotspot dan HP lain ikut hotspot itu. Matikan VPN di kedua HP.

### Co-op
1. Install APK yang sama di 2 HP, sambungkan ke Wi-Fi/hotspot yang sama.
2. HP pertama: **BUAT RUANGAN CO-OP**. Layar menampilkan "menunggu kawan join" +
   **IP HP host** (contoh `192.168.1.5`). Catat IP itu.
3. HP kedua: kosongkan kolom IP lalu **GABUNG CO-OP** untuk cari otomatis.
   - Kalau lebih dari ±15 detik tidak ketemu (broadcast sering diblokir
     hotspot), tekan **BATAL / KEMBALI KE MENU**, isi kolom IP dengan IP host
     dari langkah 2, lalu **GABUNG CO-OP** lagi.
4. Begitu terhubung, game mulai otomatis di kedua HP. Berdiri berdekatan dan
   **hadap arah yang sama** saat mulai, supaya posisi monster sama di kedua layar.
5. Yang dicek:
   - Monster yang sama muncul di kedua HP, bergerak sama, HP bar-nya sama.
   - Skor dan wave sama di kedua HP; menembak dari HP mana pun mengurangi
     HP monster yang sama; monster mati hilang di kedua HP.
   - Power-up yang jatuh terlihat di kedua HP dan hilang setelah diambil salah satu.
   - "HP kawan" tampil di layar. Kalau satu HP tumbang (HP habis), HP lain
     muncul tombol **REVIVE KAWAN!** — tekan sebelum 25 detik, yang tumbang
     bangkit dengan HP 50. Kalau tidak di-revive, game over di kedua HP.
   - Wave 5: boss Bara muncul sama di kedua HP.
   - Keluar ke menu dari satu HP: HP lain langsung tahu (game over
     "Kawan terputus"), tidak menggantung. Setelah itu bisa HOST/JOIN lagi
     tanpa restart aplikasi.
   - MAIN LAGI setelah game over: **kedua HP** tekan MAIN LAGI; yang duluan
     akan menunggu sampai yang lain ikut, baru mulai bersama.

### Versus
1. HP pertama: **BUAT RUANGAN PVP**, catat IP yang tampil.
2. HP kedua: **GABUNG PVP** (kosongkan IP untuk otomatis, atau isi IP host
   manual seperti co-op).
3. **Saling berhadapan** saat mulai. Avatar lawan tampil 5 meter di depan dan
   bergeser mengikuti gerakan/putaran HP lawan — bergerak untuk mengelak.
4. Versus **tanpa monster sama sekali** — tidak ada wave, boss, atau
   power-up; murni tembak antar pemain lewat avatar lawan.
5. Yang dicek:
   - Tembakan kena: tracer ke avatar lawan, avatar berkedip merah, angka
     damage melayang, hitmarker X (kuning saat kill), bar HP lawan di bawah
     kompas berkurang. Crosshair memerah saat membidik avatar lawan, dan
     kompas menampilkan penanda segitiga merah lawan.
   - Kena tembak lawan: layar berkedip merah, panah merah menunjuk arah
     datangnya tembakan, HP sendiri berkurang; HP di bawah 25 layar
     berdenyut merah (sekarat).
   - HP habis = avatar tumbang (rebah + mengecil), banner ronde menang/
     kalah tampil, ronde selesai di kedua HP, skor ronde sama, HP penuh
     lagi, ada jeda kebal 2 detik antar ronde. Pertama menang **3 ronde**
     = menang versus.
   - Putus koneksi di tengah: yang masih terhubung dinyatakan menang.

### Kalau gagal terhubung
- Pastikan mode sama: HOST CO-OP hanya menerima JOIN CO-OP (begitu juga versus);
  kalau beda mode, HP join menampilkan pesan penolakan yang jelas.
- Coba jalur IP manual (langkah co-op 3) — ini jalur utama bila hotspot
  memblokir broadcast.
- Pastikan kedua HP benar-benar satu jaringan (bukan satu di Wi-Fi, satu di
  data seluler), VPN mati, dan aplikasi diizinkan memakai jaringan lokal.
- Jaringan kantor/kampus sering memblokir antar-perangkat; hotspot HP sendiri
  paling bisa diandalkan.

## Catatan jujur
- Kode ini disusun di sisi Muse dan **belum dikompilasi di Unity sungguhan**,
  dan multiplayer **belum dites 2 HP sungguhan**. Kalau muncul error merah di
  Console, kirim screenshot-nya — langsung diperbaiki.
- Skala, arah hadap, dan animasi model FBX belum terverifikasi visual;
  daftar ceknya ada di atas. Model diam/raksasa/membelakangi adalah risiko
  tes pertama yang paling mungkin, dan semuanya bisa diperbaiki dari laporanmu.
- Versi tes ini memakai kamera + gyro (jalan di semua HP Android), belum
  ARCore/AR Foundation deteksi lantai. Itu tahap berikutnya setelah rasa mainnya enak.
- Multiplayer LAN tanpa server online dan tanpa biaya; latensi mengikuti
  kualitas Wi-Fi/hotspot setempat.
- Belum ada AdMob/Play Store di versi tes ini. Jangan klik iklan sendiri nanti saat rilis.
- Perhatikan sekeliling saat main; jangan berjalan mundur mengejar monster.

### Yang perlu dicek setelah perubahan landscape (2026-12-24)
- Game langsung tampil **landscape** sejak menu, tidak balik portrait;
  memutar HP ke sisi lain tetap landscape (kiri/kanan).
- HUD ala shooter terbaca di landscape: crosshair tengah, kompas atas
  tengah, skor/kill/wave kiri atas, jeda kanan atas, bar HP bawah tengah,
  amunisi + tombol TEMBAK bundar kanan bawah, slot senjata 1/2 kiri bawah
  berdampingan dan bisa diketuk, tidak ada elemen tumpang tindih.
- Menu utama/host/join, jeda, dan game over rapi di landscape.
- Umpan kamera landscape tegak, aspek utuh (tidak miring/memanjang),
  horizon datar, pandangan halus tidak bikin pusing.
- Build ulang cukup `git pull` lalu **File > Build And Run** — tidak perlu
  menjalankan **Ukkazu > Siapkan Project Android** lagi.
- Panah alert oranye kecil mengelilingi crosshair menunjuk arah monster
  yang baru menyerangmu (termasuk boss Bara; di co-op tampil di kedua HP),
  memudar ±1,5 detik — ikuti panahnya untuk menoleh ke penyerang.

### Yang perlu dicek setelah HUD spesifikasi Ukkasya (2026-12-24)
- [ ] Di ruangan terang / menghadap jendela: HP, amunisi, crosshair tetap
  terbaca (latar navy tembus pandang + outline gelap).
- [ ] Di ruangan redup: elemen gelap tidak hilang, tidak menyilaukan.
- [ ] Jempol kanan bisa TEMBAK + RELOAD bergantian dengan menggelindingkan
  jempol tanpa terangkat dari layar sambil memutar HP membidik.
- [ ] Jempol kiri ganti Pistol <-> Shotgun (slot besar kiri bawah) tanpa
  melihat ke bawah; slot aktif teal berbingkai putih.
- [ ] Tidak ada tombol tertutup notch/kamera punch-hole atau gesture bar
  (safe area); tengah layar bebas tombol.
- [ ] Banner wave muncul di atas crosshair tanpa menutupi monster tengah.
- [ ] Anak bisa menyebut HP dan sisa peluru sekilas (<2 detik): amunisi
  angka besar berubah kuning saat rendah, merah berkedip saat habis;
  bar HP hijau -> kuning (<50%) -> merah berdenyut (<25%).
- [ ] Panah oranye (monster) / merah (tembakan PVP) hanya muncul bila
  penyerang di luar bidang pandang, dari arah yang benar.
- [ ] Kompas huruf U/T/S/B bergerak sesuai putaran badan; penanda monster
  belah ketupat oranye, boss Bara ungu lebih besar, lawan segitiga merah.
- [ ] Crosshair ring memerah + menyusut saat membidik; hitmarker X putih
  saat kena, kuning + ring mengembang saat kill.
- [ ] Menu utama (judul kiri, tombol mode kanan besar, satu aksi utama
  teal), jeda, dan game over: semua tombol sekali tekan kena.
- [ ] Main 5 menit: jempol tidak pegal, tidak ada elemen mengganggu bidikan.

### Yang perlu dicek setelah paket wajib + kejar/sembunyi (2026-12-24)
- [ ] Main pertama: kartu Cara Main + Keamanan tampil sekali, LANJUT dua
  halaman, lalu game mulai. Main berikutnya langsung mulai; kartu bisa
  dibuka lagi dari menu CARA MAIN + KEAMANAN.
- [ ] PENGATURAN dari menu dan dari jeda: sensitivitas gyro/seret terasa
  berubah, ukuran tombol kecil/sedang/besar, mode kidal mencerminkan
  TEMBAK/RELOAD ke kiri dan slot senjata ke kanan, getar/suara,
  deteksi langkah nyala/mati. Tutup-buka game: pengaturan tersimpan.
- [ ] Wave bersih: panel jeda antar-wave muncul (ringkasan + HP +15),
  tombol LANJUT WAVE BERIKUTNYA bekerja, hitung mundur otomatis 10 detik
  bisa dilewati. Co-op: client melihat panel menunggu host.
- [ ] Langkah maju: melangkah fisik ke arah hadap membuat monster
  membesar/lebih dekat, indikator "Langkah" di kiri atas bertambah.
  Berbalik lalu melangkah menjauh: monster mengecil. Goyangan tangan
  biasa tidak menambah langkah terus-menerus.
- [ ] Batas area: melangkah terus satu arah sampai peringatan
  "Batas area main" — pemain virtual berhenti di radius 6 m.
- [ ] Kejar: monster terus mendekati posisi terbarumu (Kilat zig-zag
  cepat, Guntur lambat, Senja mengitari, Bara lambat). Indikator kiri
  atas menunjukkan "mengejar Xm", merah "AWAS!" saat sangat dekat.
- [ ] Sembunyi: menjauh + monster keluar bidang pandang >3 detik ->
  pesan "kehilangan jejakmu", monster bergerak ke posisi terakhir dan
  berputar mencari, tidak menyerang. Menembak atau mendekat lagi ->
  "menemukanmu lagi" dan mengejar kembali.
- [ ] Zona aman: lingkaran hijau sesudah wave; berdiri di dalamnya
  monster melambat dan tidak menyerang, indikator "ZONA AMAN".
- [ ] Co-op: monster mengejar pemain terdekat (host/kawan), jeda wave
  sinkron. Versus tidak berubah (tanpa monster, tanpa langkah).
- Catatan jujur: belum ada pelacakan posisi ARCore dan sembunyi di
  balik dinding/furnitur asli belum bisa — arah langkah = arah hadap,
  sembunyi = memutus garis pandang virtual + menjauh. ARCore occlusion
  fase berikutnya.
- [ ] PVP berlindung: tahan tombol LINDUNG (kiri) — tidak bisa menembak,
  stamina 3 detik habis lalu isi ulang ±5 detik, lepas = bisa menembak.
  Di HP lawan avatar merunduk di balik penghalang virtual; tembakan yang
  mengenai saat berlindung tampil "TERBLOKIR", HP tidak berkurang.
  Dinding asli BELUM melindungi (belum ARCore occlusion).

### Yang perlu dicek setelah perbaikan mati tanpa terlihat (2026-12-24)
- [ ] Monster spawn selalu di depan-samping arah pandang (tidak di
  belakang persis): putar badan mencari, monster ketemu lewat kompas.
- [ ] Monster di luar pandangan >4 detik: panah oranye + pesan arah
  ("di belakangmu — ikuti panah oranye") + suara peringatan.
- [ ] Serangan monster beraba-aba ±0,7 detik (boss 1,1 detik): monster
  berkedip, panah arah + suara, menjauh saat aba-aba = tidak kena.
- [ ] Dikeroyok banyak monster: HP tidak habis seketika (jeda kebal
  singkat sesudah kena); serangan dari belakang damage-nya kecil dan
  ada pesan "menyerang dari belakang — berbalik!".
- [ ] Monster tidak masuk menembus kamera: mendekat sampai jarak serang
  lalu berhenti terlihat di depan, tidak hilang di dalam layar.
- [ ] Mati: layar game over menyebut penyebab, mis. "Kamu tumbang
  diserang Guntur dari belakang."
- [ ] Bom power-up hanya mengenai monster dekat ledakan (radius 6 m),
  monster jauh tidak tiba-tiba mati.

### Yang perlu dicek setelah perubahan cari monster (2026-12-24)
Gameplay berubah: monster TIDAK lagi datang sendiri — mereka bersembunyi/
patroli pelan di sekitar area, KAMU yang berkeliling mencari.
- Awal wave: tidak ada monster yang langsung mendekat/menyerang. HUD
  menampilkan "Mencari monster... dingin/hangat/PANAS", penanda kompas
  samar berkedip, dan bunyi petunjuk berkala makin sering saat makin dekat.
- Kelilingi ruangan pelan-pelan (putar badan + melangkah, jangan berlari)
  mengikuti kompas/bunyi sampai ketemu monster, atau pandang dia beberapa
  saat dari jauh, atau tembak dia — baru dia aggro: pesan "Ketemu ...!",
  geraman, lalu dia menyerang.
- Monster menjaga jarak aman (Kilat ±2,2 m, Senja ±2,6 m, Guntur ±2,8 m,
  Bara ±3,5 m): dia TIDAK menempel/menembus kamera. Kamu mendekat terus,
  dia mundur menjaga jarak. Serangannya dari jarak itu dengan aba-aba.
- Menjauh jauh (>8 m) atau memutus pandangan lama: monster kehilangan
  jejak, bersembunyi lagi, dan harus dicari lagi.
- Wave 5: Bara bersembunyi lebih jauh, bunyi petunjuknya lebih jarang.
- Co-op: monster aggro ke pemain yang menemukannya; di HP kawan tampil
  pesan ketemu yang sesuai, dan monster menjaga jarak ke kedua pemain.

### Yang perlu dicek setelah perbaikan monster hantu (2026-12-24)
Screenshot tes fisik: HUD + HP bar monster terlihat, badan monster TIDAK
terlihat ("hantu"). Perbaikan: skinned mesh anti-cull, material Unlit
bertekstur/berwarna yang pasti ikut build, model dipaku ke titik monster
supaya animasi tidak menyeretnya pergi, validasi ukuran model dengan
fallback prosedural berwarna.
- [ ] Badan monster TERLIHAT utuh berwarna (Guntur Yeti putih bertekstur,
  Kilat Crab oranye, Senja Bat, Bara Dragon boss wave 5) — bukan hanya
  HP bar/penanda melayang, bukan pink, bukan transparan.
- [ ] Monster tetap terlihat saat bergerak/berputar dan saat animasi
  Walk/Flying jalan; badannya tidak berjalan menjauh meninggalkan HP bar.
- [ ] Kena tembak: badan berkedip merah lalu kembali ke warna/tekstur asal.
- [ ] Avatar lawan + penghalang LINDUNG di versus terlihat berwarna.
- [ ] Power-up dan monster prosedural (bila model gagal) terlihat berwarna.
