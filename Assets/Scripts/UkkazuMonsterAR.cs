// Ukkazu Monster Hunter AR — game lengkap dalam kode.
// Tidak perlu menyusun scene: bootstrap otomatis membuat kamera, UI, dan gameplay.
// Mode: Single Player, Co-op LAN 2 HP, Versus LAN 2 HP.
// Monster: model Quaternius CC0 (Guntur/Kilat/Senja/Bara), fallback prosedural.
// Kamera HP jadi latar, arah pandang mengikuti gyro (atau seret layar bila tanpa gyro).
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace UkkazuMonsterAR
{
    public enum GameMode { Single, CoopHost, CoopClient, VersusHost, VersusClient }
    public enum MonsterType { Brute, Runner, Flyer, Boss }

    public class Monster : MonoBehaviour
    {
        public int id;
        public MonsterType type;
        public float hp, maxHp, speed, damage, attackRange = 1.4f;
        public int scoreValue;
        public bool replica;               // true di HP client co-op: posisi dari host
        public Vector3 netTarget;
        public float lastNetSeen;          // terakhir dikirim host (replica)
        public float height = 1.6f;        // tinggi visual (bidik & popup)
        float attackTimer, zigSeed, baseY;
        float windupTimer; bool winding; // aba-aba sebelum damage masuk
        // Cari monster: monster bersembunyi/patroli pelan di wilayahnya
        // dan TIDAK datang sendiri. Pemain yang berkeliling mencari;
        // monster baru aggro (menyerang) bila pemain masuk radius
        // deteksi, menembaknya, atau memandangnya cukup lama. Saat
        // aggro pun monster menjaga jarak aman, tidak menempel kamera.
        public bool searching;      // pernah aggro lalu kehilangan jejak
        public bool aggro;
        public bool aggroToPartner; // co-op host: targetnya kawan client
        public float unseenTimer, searchTimer;
        public Vector3 lastSeenPos;
        public Vector3 patrolCenter, patrolTarget;
        float patrolTimer, lookTimer;
        bool lostAnnounced;
        public float KeepDistance => type == MonsterType.Boss ? 3.5f
            : type == MonsterType.Brute ? 2.8f
            : type == MonsterType.Runner ? 2.2f : 2.6f;
        public float DetectRadius => type == MonsterType.Boss ? 5f : 4.5f;
        Transform hpBar, hpBarBg;
        Renderer[] renderers;
        Color[] baseColors;
        float flashTimer;

        public void Setup(int newId, MonsterType t, float hpScale, float speedScale)
        {
            id = newId; type = t; zigSeed = UnityEngine.Random.value * 10f;
            if (t == MonsterType.Brute) { maxHp = 90; speed = 0.45f; damage = 18; scoreValue = 150; }
            else if (t == MonsterType.Runner) { maxHp = 30; speed = 1.35f; damage = 8; scoreValue = 100; }
            else if (t == MonsterType.Boss)
            { maxHp = 450; speed = 0.35f; damage = 25; scoreValue = 1000; }
            else { maxHp = 50; speed = 0.8f; damage = 12; scoreValue = 125; }
            // Serangan jarak jauh/lompatan dari jarak aman, bukan gigitan
            // menempel: jangkauan serang sedikit di luar jarak jaga.
            attackRange = KeepDistance + 0.6f;
            patrolCenter = transform.position;
            patrolTarget = transform.position;
            maxHp *= hpScale; hp = maxHp; speed *= speedScale;
            baseY = transform.position.y;
            renderers = GetComponentsInChildren<Renderer>();
            baseColors = new Color[renderers.Length];
            for (int i = 0; i < renderers.Length; i++)
                baseColors[i] = renderers[i].material.color;
        }

        public void SetHpBar(Transform bar, Transform bg) { hpBar = bar; hpBarBg = bg; }

        // Model FBX dipaku ke titik monster: klip Walk/Flying legacy
        // bisa membawa kurva posisi root yang membuat badan model
        // berjalan menjauh dari root monster (HP bar tetap, badan
        // hilang = "hantu"). LateUpdate jalan sesudah animasi.
        Transform pinModel, pinArmature;
        Vector3 pinModelPos, pinArmaturePos;
        public void PinModel(Transform model, Transform armature)
        {
            pinModel = model;
            pinModelPos = model != null ? model.localPosition : Vector3.zero;
            pinArmature = armature;
            pinArmaturePos = armature != null
                ? armature.localPosition : Vector3.zero;
        }

        void LateUpdate()
        {
            if (pinModel != null) pinModel.localPosition = pinModelPos;
            if (pinArmature != null)
                pinArmature.localPosition = pinArmaturePos;
        }

        public void Flash()
        {
            // Merah terang lebih lama: putih tidak terlihat di Yeti putih.
            flashTimer = 0.22f;
            foreach (var r in renderers)
                if (r != null) r.material.color = new Color(1f, 0.25f, 0.2f);
        }

        void Update()
        {
            var game = Game.Instance;
            if (game == null || !game.Playing) return;

            if (flashTimer > 0f)
            {
                flashTimer -= Time.deltaTime;
                if (flashTimer <= 0f)
                    for (int i = 0; i < renderers.Length; i++)
                        renderers[i].material.color = baseColors[i];
            }

            if (hpBar != null)
            {
                float f = Mathf.Clamp01(hp / maxHp);
                hpBar.localScale = new Vector3(0.9f * f, 0.09f, 0.01f);
                hpBar.localPosition = new Vector3(-0.45f * (1f - f), hpBar.localPosition.y, 0f);
                if (hpBarBg != null)
                {
                    hpBarBg.rotation = Quaternion.LookRotation(
                        hpBarBg.position - game.PlayerCamera.transform.position);
                }
            }

            Vector3 playerPos = game.PlayerWorldPos;
            if (replica)
            {
                transform.position = Vector3.Lerp(transform.position, netTarget, 8f * Time.deltaTime);
                FaceTowards(playerPos);
                // Replica hanya menyerang client bila host bilang monster
                // ini aggro ke kawan (aggroToPartner dari sudut host).
                if (aggro && aggroToPartner && !game.InSafeZone(playerPos))
                    TryAttack(game, playerPos);
                return;
            }

            // Kandidat pemain terdekat (host/kawan di co-op).
            Vector3 nearestPos = game.ChaseTargetFor(transform.position);
            bool nearestIsPartner = !game.IsLocalChaseTarget(nearestPos);
            float nearestDist = FlatDist(transform.position, nearestPos);

            if (!aggro)
            {
                // Belum ketemu: patroli pelan di wilayah sendiri, tidak
                // mendekati pemain. Aggro bila pemain masuk radius
                // deteksi atau memandang monster cukup lama.
                bool looking = game.PlayerLookingAt(this, nearestPos,
                    nearestIsPartner);
                lookTimer = looking && nearestDist < 9f
                    ? lookTimer + Time.deltaTime : 0f;
                if (nearestDist <= DetectRadius || lookTimer > 0.8f)
                {
                    BecomeAggro(game, nearestIsPartner, nearestPos);
                }
                else
                {
                    Patrol(game);
                    return;
                }
            }

            // Aggro: target pemain yang menemukannya (bisa berpindah ke
            // pemain lain yang jauh lebih dekat, supaya adil di co-op).
            Vector3 chasePos = game.AggroTargetFor(this);
            bool targetIsPartner = !game.IsLocalChaseTarget(chasePos);
            float dist = FlatDist(transform.position, chasePos);
            if (nearestDist < dist - 1.5f)
            {
                aggroToPartner = nearestIsPartner;
                chasePos = nearestPos;
                targetIsPartner = nearestIsPartner;
                dist = nearestDist;
            }
            bool seen = game.MonsterSeesPlayer(this, chasePos);
            if (seen)
            {
                unseenTimer = 0f;
                lastSeenPos = chasePos;
            }
            else unseenTimer += Time.deltaTime;

            // Pemain menjauh jauh / memutus pandangan lama: monster
            // kehilangan jejak, kembali bersembunyi-patrol di sekitar
            // posisi terakhir; pemain harus mencarinya lagi.
            if (dist > 8f || (unseenTimer > 4f && dist > 5f))
            {
                aggro = false;
                searching = true; searchTimer = 0f;
                winding = false;
                patrolCenter = transform.position;
                patrolTarget = transform.position;
                if (!lostAnnounced)
                {
                    lostAnnounced = true;
                    game.OnMonsterLostPlayer(this);
                }
                Patrol(game);
                return;
            }

            if (winding && dist > attackRange + 0.9f)
                winding = false; // pemain menjauh: aba-aba batal

            // Jaga jarak aman ke SEMUA pemain: terlalu dekat = mundur
            // (kite), terlalu jauh = mendekat terbatas, di tengah =
            // mengitari pelan sambil menyerang dari jarak aman.
            float keep = KeepDistance;
            Vector3 moveDir = Vector3.zero;
            float moveSpeed = 0f;
            if (nearestDist < keep - 0.2f)
            {
                moveDir = transform.position - nearestPos;
                moveDir.y = 0f;
                if (moveDir.sqrMagnitude < 0.01f)
                    moveDir = new Vector3(1f, 0f, 0f);
                moveDir.Normalize();
                // Mentok tepi area: menyamping, jangan menembus pemain.
                Vector3 probe = transform.position + moveDir * 1.2f;
                if (probe.x * probe.x + probe.z * probe.z > 121f)
                    moveDir = new Vector3(-moveDir.z, 0f, moveDir.x);
                moveSpeed = Mathf.Max(speed, 0.85f);
            }
            else if (dist > keep + 0.35f)
            {
                moveDir = chasePos - transform.position;
                moveDir.y = 0f; moveDir.Normalize();
                if (type == MonsterType.Runner)
                {
                    Vector3 side = new Vector3(-moveDir.z, 0, moveDir.x);
                    moveDir = (moveDir + side *
                        Mathf.Sin(Time.time * 3f + zigSeed) * 0.7f).normalized;
                }
                if (type == MonsterType.Flyer)
                {
                    Vector3 side = new Vector3(-moveDir.z, 0, moveDir.x);
                    moveDir = (moveDir + side * 0.55f).normalized;
                }
                moveSpeed = speed * game.ChaseSpeedMul(this, dist);
            }
            else
            {
                // Di jarak aman: mengitari pelan, tetap menghadap pemain.
                Vector3 to = chasePos - transform.position; to.y = 0f;
                if (to.sqrMagnitude > 0.01f)
                {
                    to.Normalize();
                    moveDir = new Vector3(-to.z, 0f, to.x) *
                        (type == MonsterType.Flyer ? 1f : 0.45f);
                    moveSpeed = speed * 0.55f;
                }
            }
            if (game.PlayerInSafeZoneNow) moveSpeed *= 0.35f;
            if (moveSpeed > 0f && moveDir.sqrMagnitude > 0.01f)
            {
                Vector3 next = transform.position +
                    moveDir.normalized * moveSpeed * Time.deltaTime;
                float r = Mathf.Sqrt(next.x * next.x + next.z * next.z);
                if (r > 11f) { next.x *= 11f / r; next.z *= 11f / r; }
                next.y = baseY + (type == MonsterType.Flyer ||
                    type == MonsterType.Boss
                    ? Mathf.Sin(Time.time * 2.5f + zigSeed) * 0.25f : 0f);
                transform.position = next;
            }
            FaceTowards(chasePos);
            if (!game.PlayerInSafeZoneNow &&
                (targetIsPartner || true))
                TryAttack(game, chasePos);
        }

        public void BecomeAggro(Game game, bool toPartner, Vector3 targetPos)
        {
            bool wasAggro = aggro;
            aggro = true;
            aggroToPartner = toPartner;
            searching = false;
            lostAnnounced = false;
            unseenTimer = 0f;
            lookTimer = 0f;
            lastSeenPos = targetPos;
            if (!wasAggro && game != null)
                game.OnMonsterAggro(this, toPartner);
        }

        // Patroli pelan di wilayah sendiri: jalan ke titik acak dekat
        // patrolCenter, berhenti sebentar, ulangi. Tidak mendekati
        // pemain; bila pemain terlalu dekat tanpa aggro (mis. zona
        // aman), monster menjauh menjaga jarak.
        void Patrol(Game game)
        {
            Vector3 nearestPos = game.ChaseTargetFor(transform.position);
            float nearestDist = FlatDist(transform.position, nearestPos);
            Vector3 dir = Vector3.zero;
            float moveSpeed = 0f;
            if (nearestDist < KeepDistance)
            {
                dir = transform.position - nearestPos; dir.y = 0f;
                if (dir.sqrMagnitude > 0.01f)
                {
                    dir.Normalize();
                    moveSpeed = 0.8f;
                }
            }
            else
            {
                patrolTimer -= Time.deltaTime;
                float goalDist = FlatDist(transform.position, patrolTarget);
                if (goalDist < 0.35f || patrolTimer <= 0f)
                {
                    float ang = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
                    float rad = UnityEngine.Random.Range(0.6f, 1.8f);
                    patrolTarget = new Vector3(
                        patrolCenter.x + Mathf.Cos(ang) * rad,
                        transform.position.y,
                        patrolCenter.z + Mathf.Sin(ang) * rad);
                    patrolTimer = UnityEngine.Random.Range(3f, 6f);
                }
                if (goalDist >= 0.35f)
                {
                    dir = patrolTarget - transform.position; dir.y = 0f;
                    if (dir.sqrMagnitude > 0.01f)
                    {
                        dir.Normalize();
                        moveSpeed = Mathf.Min(speed, 0.55f) * 0.55f;
                    }
                }
            }
            if (moveSpeed > 0f)
            {
                Vector3 next = transform.position +
                    dir * moveSpeed * Time.deltaTime;
                float r = Mathf.Sqrt(next.x * next.x + next.z * next.z);
                if (r > 11f) { next.x *= 11f / r; next.z *= 11f / r; }
                next.y = baseY + (type == MonsterType.Flyer ||
                    type == MonsterType.Boss
                    ? Mathf.Sin(Time.time * 2.5f + zigSeed) * 0.25f : 0f);
                transform.position = next;
                FaceTowards(transform.position + dir);
            }
            else
            {
                // Diam berjaga: berputar pelan memantau wilayahnya.
                transform.Rotate(0f, 18f * Time.deltaTime, 0f);
                Vector3 p = transform.position;
                p.y = baseY + (type == MonsterType.Flyer ||
                    type == MonsterType.Boss
                    ? Mathf.Sin(Time.time * 2.5f + zigSeed) * 0.25f : 0f);
                transform.position = p;
            }
        }

        static float FlatDist(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        void FaceTowards(Vector3 playerPos)
        {
            Vector3 look = playerPos - transform.position; look.y = 0f;
            if (look.sqrMagnitude > 0.001f)
                transform.rotation = Quaternion.Slerp(transform.rotation,
                    Quaternion.LookRotation(look), 6f * Time.deltaTime);
        }

        void TryAttack(Game game, Vector3 playerPos)
        {
            float dist = FlatDist(transform.position, playerPos);
            attackTimer -= Time.deltaTime;
            if (!aggro) return;
            // Jangan pernah menempel/menembus kamera: pemain yang
            // melangkah masuk membuat monster didorong keluar ke jarak
            // aman (gerakan kite di Update menghaluskannya; ini pagar
            // terakhir supaya monster selalu terlihat utuh).
            if (dist < KeepDistance && dist > 0.01f && !replica)
            {
                Vector3 away = transform.position - playerPos;
                away.y = 0f; away.Normalize();
                Vector3 pushed = playerPos + away * KeepDistance;
                pushed.y = transform.position.y;
                transform.position = pushed;
                dist = KeepDistance;
            }
            if (winding)
            {
                windupTimer -= Time.deltaTime;
                FaceTowards(playerPos);
                if (windupTimer <= 0f)
                {
                    winding = false;
                    attackTimer = 1.9f;
                    // Damage hanya bila pemain masih dalam jangkauan:
                    // menjauh saat aba-aba = serangan meleset.
                    if (dist <= attackRange + 0.9f &&
                        (replica || game.IsLocalChaseTarget(playerPos)))
                        game.DamagePlayer(damage, null,
                            transform.position, this);
                }
                return;
            }
            if (dist <= attackRange + 0.2f && dist >= KeepDistance - 0.35f && attackTimer <= 0f)
            {
                // Aba-aba dulu (boss lebih lama): panah arah + suara +
                // kedip, pemain sempat berbalik/menjauh sebelum kena.
                winding = true;
                windupTimer = type == MonsterType.Boss ? 1.1f : 0.7f;
                Flash();
                game.OnMonsterWindup(this);
            }
        }
    }

    public class PowerUp : MonoBehaviour
    {
        public string kind; // medkit | ammo | bomb
        public int id;
        void Update()
        {
            transform.Rotate(0f, 90f * Time.deltaTime, 0f);
            var p = transform.position;
            p.y = 1.1f + Mathf.Sin(Time.time * 3f) * 0.12f;
            transform.position = p;
        }
    }

    public class BurstParticle : MonoBehaviour
    {
        public Vector3 velocity;
        float life = 0.6f;
        void Update()
        {
            life -= Time.deltaTime;
            velocity += Vector3.down * 4f * Time.deltaTime;
            transform.position += velocity * Time.deltaTime;
            transform.localScale *= (1f - 2.2f * Time.deltaTime);
            if (life <= 0f) Destroy(gameObject);
        }
    }

    // Garis peluru singkat (tracer) yang memudar.
    public class Tracer : MonoBehaviour
    {
        LineRenderer line;
        float life = 0.09f, maxLife = 0.09f;
        public void Init(Vector3 from, Vector3 to, Color color)
        {
            line = gameObject.AddComponent<LineRenderer>();
            line.positionCount = 2;
            line.SetPosition(0, from);
            line.SetPosition(1, to);
            line.startWidth = 0.035f;
            line.endWidth = 0.012f;
            var shader = Shader.Find("Sprites/Default");
            if (shader != null) line.material = new Material(shader);
            line.startColor = color;
            line.endColor = new Color(color.r, color.g, color.b, 0.15f);
            line.shadowCastingMode =
                UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
        }
        void Update()
        {
            life -= Time.deltaTime;
            if (life <= 0f) { Destroy(gameObject); return; }
            if (line != null)
            {
                var c = line.startColor;
                c.a = Mathf.Clamp01(life / maxLife);
                line.startColor = c;
            }
        }
    }

    // Angka damage / skor melayang naik lalu hilang.
    public class DamagePopup : MonoBehaviour
    {
        TextMesh text;
        float life = 0.85f;
        public void Init(string label, Color color, float size)
        {
            text = gameObject.AddComponent<TextMesh>();
            text.text = label;
            text.fontSize = 64;
            text.characterSize = size;
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center;
            text.color = color;
            var f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (f == null) f = Resources.GetBuiltinResource<Font>("Arial.ttf");
            if (f != null)
            {
                text.font = f;
                var r = GetComponent<MeshRenderer>();
                if (r != null) r.material = f.material;
            }
        }
        void Update()
        {
            life -= Time.deltaTime;
            transform.position += Vector3.up * 0.9f * Time.deltaTime;
            var cam = Camera.main;
            if (cam != null)
                transform.rotation = Quaternion.LookRotation(
                    transform.position - cam.transform.position);
            if (text != null)
            {
                var c = text.color;
                c.a = Mathf.Clamp01(life / 0.4f);
                text.color = c;
            }
            if (life <= 0f) Destroy(gameObject);
        }
    }

    public partial class Game : MonoBehaviour
    {
        public static Game Instance;
        public Camera PlayerCamera;
        public bool Playing { get; private set; }
        public GameMode Mode { get; private set; } = GameMode.Single;
        public bool IsHost => Mode == GameMode.CoopHost || Mode == GameMode.VersusHost;
        public bool IsClient => Mode == GameMode.CoopClient || Mode == GameMode.VersusClient;
        public bool IsVersus => Mode == GameMode.VersusHost || Mode == GameMode.VersusClient;
        public bool IsCoop => Mode == GameMode.CoopHost || Mode == GameMode.CoopClient;

        // --- state ---
        float playerHp = 100f;
        int score, wave, kills, versusWins, opponentWins;
        int toSpawn, nextMonsterId = 1;
        float spawnTimer, intermissionTimer, netTimer, statusTimer;
        bool downed, partnerDowned, gameOverShown;
        bool waitingForPeer, netFailed, bossSpawned;
        int sessionGen, downCount, nextPowerUpId = 1;
        float partnerHpValue = 100f, waitingSince, versusInvulnUntil;
        public int VersusRound => versusWins + opponentWins + 1;
        int headshotCombo;
        float damageBoostTimer;

        // senjata: 0 pistol, 1 shotgun
        int weapon;
        int[] ammo = { 12, 6 };
        int[] magSize = { 12, 6 };
        float[] weaponDamage = { 12f, 48f };
        float[] weaponRate = { 0.25f, 0.9f };
        float[] reloadTime = { 1.1f, 2.1f };
        float shootCooldown, reloadTimer;
        bool reloading;

        readonly Dictionary<int, Monster> monsters = new Dictionary<int, Monster>();
        readonly List<PowerUp> powerUps = new List<PowerUp>();
        GameObject opponentAvatar;
        float opponentHp = 100f, opponentYawDelta;
        // Berlindung PVP: dinding asli BELUM melindungi (belum ada
        // ARCore occlusion); tombol LINDUNG = penghalang virtual.
        bool covering, opponentCovering;
        float coverStamina = 3f, coverVulnerableUntil;
        Button coverButton;
        GameObject opponentCoverObj;
        // Efek damage PVP: flash avatar, avatar tumbang, indikator arah.
        float opponentFlashTimer, avatarFallTimer, hurtDirTimer, hurtDirAngle;
        float monsterDirTimer, monsterDirAngle;
        Monster lastAttacker;
        float monsterDamageImmuneUntil, unseenWarnTimer;
        string lastDamageCause = "";
        Renderer[] opponentRenderers;
        Color[] opponentColors;

        // --- kamera / gyro ---
        WebCamTexture webcam;
        GameObject webcamQuad;
        int webcamQuadW, webcamQuadH, webcamQuadRot;
        float webcamQuadAspect;
        float yaw, pitch, yawOffset, startYaw;
        bool gyroOn, calibrated;
        Quaternion smoothedRot;
        bool smoothInit;
        float hitmarkerTimer, killFeedTimer;
        bool hitmarkerKill;
        Vector2 lastDrag;
        bool dragging;

        // --- UI ---
        Canvas canvas;
        Transform safeRoot;
        GameObject menuPanel, hudPanel, pausePanel, overPanel;
        GameObject bannerPanel, statusPanel, killFeedPanel;
        Text scoreText, waveText, ammoText, statusText, messageText, overText, menuInfoText;
        Text killFeedText, weaponText, pauseInfoText, opponentNameText;
        Text slot1Text, slot2Text, slot1Ammo, slot2Ammo, hpNumberText;
        Image hpFill, damageFlash, crosshairRing, slot1Img, slot2Img;
        Image opponentHpFill, opponentHpBg;
        Image damageDirImg, monsterDirImg, hitmarkerRing;
        Image fireFill, fireIcon, reloadFill, reloadIcon;
        Outline slot1Border, slot2Border;
        RectTransform crosshairGroup, hitmarkerGroup;
        List<Image> crosshairParts, hitmarkerParts, compassTicks;
        Text[] compassLetters;
        Image compassMonsterMark, compassBossMark, compassOpponentMark;
        readonly List<string> killFeedLines = new List<string>();
        Button reviveButton, cancelButton, fireButton, reloadButton;
        InputField ipInput;
        AudioSource audioSource;
        AudioClip shootClip, hitClip, killClip, hurtClip, powerClip;
        bool soundOn = true;

        // --- pengaturan tersimpan (PlayerPrefs) ---
        float gyroSens = 1f, dragSens = 1f;
        int buttonSize = 1; // 0 kecil, 1 sedang, 2 besar
        bool leftHanded, vibrateOn = true, stepDetectOn = true;
        GameObject settingsPanel, tutorialPanel, breakPanel;
        Text settingsText, tutorialText, breakText;
        Button breakButton;
        bool settingsFromPause;
        int tutorialPage;
        GameMode pendingMode; bool hasPendingMode, tutorialBypass;

        // --- posisi pemain virtual + deteksi langkah ---
        // Tanpa ARCore belum ada pelacakan posisi sejati: langkah fisik
        // dideteksi accelerometer, pemain virtual bergerak ke arah hadap.
        public Vector3 PlayerWorldPos => playerPos;
        Vector3 playerPos = new Vector3(0f, 1.6f, 0f);
        Vector3 partnerPos = new Vector3(0f, 1.6f, 0f);
        bool partnerPosKnown;
        public float partnerYawDeg; // arah hadap kawan (dari PHP)
        float searchCueTimer;
        int stepCount;
        float accelSmooth = 1f, lastStepTime = -9f, recentStepRate;
        bool stepArmed = true;
        float areaWarnTimer;
        Text stateText;

        // --- jeda antar-wave + zona aman ---
        bool waveBreak;
        float breakTimer;
        GameObject safeZoneObj;
        Vector3 safeZonePos; float safeZoneUntil;
        public bool PlayerInSafeZoneNow =>
            safeZoneObj != null && Time.time < safeZoneUntil &&
            InSafeZone(playerPos);
        public bool InSafeZone(Vector3 pos) =>
            safeZoneObj != null && Time.time < safeZoneUntil &&
            Vector2.Distance(new Vector2(pos.x, pos.z),
                new Vector2(safeZonePos.x, safeZonePos.z)) < 1.6f;

        LanNetwork net;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (Instance != null) return;
            var go = new GameObject("UkkazuMonsterAR");
            DontDestroyOnLoad(go);
            go.AddComponent<Game>();
        }

        void Awake()
        {
            Instance = this;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            // Landscape penuh ala shooter mobile: kunci landscape,
            // autorotate hanya kiri/kanan, portrait mati.
            Screen.orientation = ScreenOrientation.LandscapeLeft;
            Screen.autorotateToPortrait = false;
            Screen.autorotateToPortraitUpsideDown = false;
            Screen.autorotateToLandscapeLeft = true;
            Screen.autorotateToLandscapeRight = true;
            LoadSettings();
            BuildCamera();
            BuildAudio();
            BuildUI();
            ApplyLayoutSettings();
            InitStepSensor();
            net = gameObject.AddComponent<LanNetwork>();
            net.OnMessage = HandleNetworkMessage;
            ShowMenu();
            StartCoroutine(StartWebcam());
            InitGyro();
        }

        // ================= KAMERA & INPUT =================
        void BuildCamera()
        {
            foreach (var cam in FindObjectsByType<Camera>(FindObjectsSortMode.None))
                cam.gameObject.SetActive(false);
            var camGo = new GameObject("PlayerCamera");
            camGo.transform.SetParent(transform, false);
            camGo.transform.position = new Vector3(0f, 1.6f, 0f);
            PlayerCamera = camGo.AddComponent<Camera>();
            PlayerCamera.clearFlags = CameraClearFlags.SolidColor;
            PlayerCamera.backgroundColor = Color.black;
            // 65 derajat vertikal di landscape: pandangan lebar ala
            // shooter mobile, tapi tidak selebar yang bikin pusing.
            PlayerCamera.fieldOfView = 65f;
            PlayerCamera.nearClipPlane = 0.05f;
            PlayerCamera.farClipPlane = 100f;
            camGo.AddComponent<AudioListener>();

            var lightGo = new GameObject("Light");
            lightGo.transform.SetParent(transform, false);
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
        }

        IEnumerator StartWebcam()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(
                    UnityEngine.Android.Permission.Camera))
                UnityEngine.Android.Permission.RequestUserPermission(
                    UnityEngine.Android.Permission.Camera);
            yield return new WaitForSeconds(0.5f);
#endif
            yield return Application.RequestUserAuthorization(UserAuthorization.WebCam);
            if (!Application.HasUserAuthorization(UserAuthorization.WebCam))
            {
                SetMenuInfo("Izin kamera ditolak. Game tetap jalan dengan latar gelap; " +
                            "izinkan kamera di pengaturan HP untuk mode AR.");
                yield break;
            }
            var devices = WebCamTexture.devices;
            if (devices.Length == 0) yield break;
            string chosen = devices[0].name;
            foreach (var d in devices) if (!d.isFrontFacing) { chosen = d.name; break; }
            webcam = new WebCamTexture(chosen, 1280, 720, 30);
            webcam.Play();

            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "CameraBackground";
            Destroy(quad.GetComponent<Collider>());
            quad.transform.SetParent(PlayerCamera.transform, false);
            quad.transform.localPosition = new Vector3(0f, 0f, 45f);
            var mat = new Material(UnlitShader());
            mat.mainTexture = webcam;
            quad.GetComponent<Renderer>().material = mat;
            webcamQuad = quad;
            webcamQuadW = 0; // paksa hitung ulang ukuran/rotasi
            UpdateWebcamQuad();
        }

        // Umpan kamera landscape yang benar: hormati videoRotationAngle
        // (berubah mengikuti orientasi layar; tanpa ini gambar miring)
        // dan crop-to-fill menjaga aspek (tanpa ini gambar memanjang).
        void UpdateWebcamQuad()
        {
            if (webcam == null || webcamQuad == null || !webcam.isPlaying)
                return;
            int w = webcam.width, hgt = webcam.height;
            if (w < 16 || hgt < 16) return;
            int rot = webcam.videoRotationAngle;
            float aspectNow = PlayerCamera.aspect;
            if (w == webcamQuadW && hgt == webcamQuadH && rot == webcamQuadRot &&
                Mathf.Abs(aspectNow - webcamQuadAspect) < 0.01f)
                return;
            webcamQuadW = w; webcamQuadH = hgt; webcamQuadRot = rot;
            webcamQuadAspect = aspectNow;

            bool rotated = rot == 90 || rot == 270;
            float texAspect = rotated ? (float)hgt / w : (float)w / hgt;
            float screenAspect = PlayerCamera.aspect;
            float frustumH = 2f * 45f *
                Mathf.Tan(PlayerCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float frustumW = frustumH * screenAspect;
            // Crop-to-fill: sisi yang berlebih keluar layar, aspek utuh.
            float worldW, worldH;
            if (texAspect > screenAspect)
            { worldH = frustumH; worldW = frustumH * texAspect; }
            else
            { worldW = frustumW; worldH = frustumW / texAspect; }
            worldW *= 1.02f; worldH *= 1.02f;

            var t = webcamQuad.transform;
            t.localRotation = Quaternion.Euler(0f, 0f, -rot);
            // Quad terputar 90/270: sumbu lokal X jadi vertikal dunia.
            float mirror = webcam.videoVerticallyMirrored ? -1f : 1f;
            t.localScale = rotated
                ? new Vector3(worldH, worldW * mirror, 1f)
                : new Vector3(worldW, worldH * mirror, 1f);
        }

        // Project Built-in Render Pipeline (tanpa paket URP). Shader
        // yang dicari harus yang benar-benar ikut build: Unlit bawaan
        // terbukti tampil di HP (HP bar hijau terlihat di screenshot
        // tes fisik), sedangkan "Standard"/URP Lit dari kode bisa
        // ter-strip sehingga objek prosedural/avatar/cover hilang
        // atau pink. Unlit juga terang di latar kamera ruangan.
        static Shader UnlitShader()
        {
            var s = Shader.Find("Unlit/Texture");
            if (s == null) s = Shader.Find("Unlit/Color");
            if (s == null) s = Shader.Find("Sprites/Default");
            if (s == null) s = Shader.Find("Universal Render Pipeline/Unlit");
            return s;
        }

        static Material ColoredMaterial(Color c)
        {
            var s = Shader.Find("Unlit/Color");
            if (s == null) s = UnlitShader();
            var m = new Material(s);
            m.color = c;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            return m;
        }

        void InitGyro()
        {
#if ENABLE_INPUT_SYSTEM
            if (AttitudeSensor.current != null)
            {
                InputSystem.EnableDevice(AttitudeSensor.current);
                gyroOn = true;
            }
#elif ENABLE_LEGACY_INPUT_MANAGER
            if (SystemInfo.supportsGyroscope)
            {
                Input.gyro.enabled = true;
                gyroOn = true;
            }
#endif
        }

        Quaternion ReadGyroRotation()
        {
#if ENABLE_INPUT_SYSTEM
            if (AttitudeSensor.current != null)
            {
                var a = AttitudeSensor.current.attitude.ReadValue();
                return Quaternion.Euler(90f, 0f, 0f) * new Quaternion(a.x, a.y, -a.z, -a.w);
            }
#elif ENABLE_LEGACY_INPUT_MANAGER
            if (Input.gyro.enabled)
            {
                var a = Input.gyro.attitude;
                return Quaternion.Euler(90f, 0f, 0f) * new Quaternion(a.x, a.y, -a.z, -a.w);
            }
#endif
            return Quaternion.Euler(pitch, yaw, 0f);
        }

        void UpdateLook()
        {
            // Seret layar = putar pandangan (cadangan tanpa gyro / di editor).
            Vector2? dragPos = null; bool dragActive = false;
#if ENABLE_INPUT_SYSTEM
            if (Touchscreen.current != null && Touchscreen.current.primaryTouch.press.isPressed)
            { dragActive = true; dragPos = Touchscreen.current.primaryTouch.position.ReadValue(); }
            else if (Mouse.current != null && Mouse.current.leftButton.isPressed)
            { dragActive = true; dragPos = Mouse.current.position.ReadValue(); }
#elif ENABLE_LEGACY_INPUT_MANAGER
            if (Input.touchCount > 0)
            { dragActive = true; dragPos = Input.GetTouch(0).position; }
            else if (Input.GetMouseButton(0))
            { dragActive = true; dragPos = Input.mousePosition; }
#endif
            if (dragActive && dragPos.HasValue)
            {
                if (dragging)
                {
                    Vector2 d = dragPos.Value - lastDrag;
                    // Abaikan seretan dari zona tombol: tembak/reload
                    // kanan bawah dan slot senjata kiri bawah.
                    bool fireSide = leftHanded
                        ? lastDrag.x < Screen.width * 0.30f
                        : lastDrag.x > Screen.width * 0.70f;
                    bool slotSide = leftHanded
                        ? lastDrag.x > Screen.width * 0.68f
                        : lastDrag.x < Screen.width * 0.32f;
                    bool onButtons =
                        (fireSide && lastDrag.y < Screen.height * 0.46f) ||
                        (slotSide && lastDrag.y < Screen.height * 0.22f);
                    if (!onButtons)
                    {
                        yaw += d.x * 0.14f * dragSens;
                        pitch = Mathf.Clamp(pitch - d.y * 0.14f * dragSens, -55f, 55f);
                    }
                }
                lastDrag = dragPos.Value; dragging = true;
            }
            else dragging = false;

            Quaternion rot = gyroOn ? ReadGyroRotation() : Quaternion.Euler(pitch, yaw, 0f);
            if (!calibrated)
            {
                startYaw = rot.eulerAngles.y;
                yawOffset = -startYaw;
                calibrated = true;
            }
            rot = Quaternion.Euler(0f, yawOffset, 0f) * rot;
            // Buang roll: horizon tetap datar walau HP miring — sumber
            // utama pusing di versi sebelumnya.
            Vector3 fwd = rot * Vector3.forward;
            if (Mathf.Abs(fwd.y) < 0.985f)
                rot = Quaternion.LookRotation(fwd, Vector3.up);
            // Low-pass: gyro mentah bergetar; haluskan, tapi tetap responsif.
            if (!smoothInit) { smoothedRot = rot; smoothInit = true; }
            else
            {
                float k = 1f - Mathf.Exp(-10f * gyroSens * Time.deltaTime);
                if (Quaternion.Angle(smoothedRot, rot) > 0.04f)
                    smoothedRot = Quaternion.Slerp(smoothedRot, rot, k);
            }
            PlayerCamera.transform.rotation = smoothedRot;
            PlayerCamera.transform.position = playerPos;
        }

        // ===== PENGATURAN / LANGKAH / KEJAR-SEMBUNYI =====
        void LoadSettings()
        {
            gyroSens = PlayerPrefs.GetFloat("UkkazuGyroSens", 1f);
            dragSens = PlayerPrefs.GetFloat("UkkazuDragSens", 1f);
            buttonSize = PlayerPrefs.GetInt("UkkazuButtonSize", 1);
            leftHanded = PlayerPrefs.GetInt("UkkazuLeftHanded", 0) == 1;
            vibrateOn = PlayerPrefs.GetInt("UkkazuVibrate", 1) == 1;
            soundOn = PlayerPrefs.GetInt("UkkazuSound", 1) == 1;
            stepDetectOn = PlayerPrefs.GetInt("UkkazuStepDetect", 1) == 1;
        }

        void SaveSettings()
        {
            PlayerPrefs.SetFloat("UkkazuGyroSens", gyroSens);
            PlayerPrefs.SetFloat("UkkazuDragSens", dragSens);
            PlayerPrefs.SetInt("UkkazuButtonSize", buttonSize);
            PlayerPrefs.SetInt("UkkazuLeftHanded", leftHanded ? 1 : 0);
            PlayerPrefs.SetInt("UkkazuVibrate", vibrateOn ? 1 : 0);
            PlayerPrefs.SetInt("UkkazuSound", soundOn ? 1 : 0);
            PlayerPrefs.SetInt("UkkazuStepDetect", stepDetectOn ? 1 : 0);
            PlayerPrefs.Save();
            RefreshSettingsText();
        }

        void InitStepSensor()
        {
#if ENABLE_INPUT_SYSTEM
            if (Accelerometer.current != null)
                InputSystem.EnableDevice(Accelerometer.current);
#endif
        }

        // Deteksi langkah: puncak magnitudo akselerasi (satuan g) dengan
        // ambang + jeda anti goyangan tangan. Arah langkah = arah hadap
        // pandangan (batas jujur tanpa ARCore: untuk menjauh, berbalik
        // dulu lalu melangkah).
        void UpdateStepDetection()
        {
            recentStepRate = Mathf.Max(0f, recentStepRate - Time.deltaTime * 0.5f);
            if (!Playing || !stepDetectOn || downed) return;
#if ENABLE_INPUT_SYSTEM
            if (Accelerometer.current == null) return;
            float mag = Accelerometer.current.acceleration.ReadValue().magnitude;
#else
            float mag = Input.acceleration.magnitude;
#endif
            accelSmooth = Mathf.Lerp(accelSmooth, mag, 0.35f);
            if (accelSmooth < 0.92f) stepArmed = true;
            if (stepArmed && accelSmooth > 1.22f &&
                Time.time - lastStepTime > 0.38f)
            {
                stepArmed = false;
                lastStepTime = Time.time;
                stepCount++;
                recentStepRate = Mathf.Min(3f, recentStepRate + 1f);
                Vector3 fwd = PlayerCamera.transform.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.01f) return;
                fwd.Normalize();
                Vector3 next = playerPos + fwd * 0.6f;
                float r = Mathf.Sqrt(next.x * next.x + next.z * next.z);
                if (r > 6f)
                {
                    next.x *= 6f / r; next.z *= 6f / r;
                    if (Time.time > areaWarnTimer)
                    {
                        areaWarnTimer = Time.time + 4f;
                        ShowMessage("Batas area main — kembali ke tengah ruangan!", 2.5f);
                    }
                }
                playerPos = next;
            }
        }

        public Vector3 ChaseTargetFor(Vector3 monsterPos)
        {
            if (Mode == GameMode.CoopHost && partnerPosKnown)
            {
                float dMe = Vector2.Distance(
                    new Vector2(monsterPos.x, monsterPos.z),
                    new Vector2(playerPos.x, playerPos.z));
                float dPartner = Vector2.Distance(
                    new Vector2(monsterPos.x, monsterPos.z),
                    new Vector2(partnerPos.x, partnerPos.z));
                if (dPartner < dMe) return partnerPos;
            }
            return playerPos;
        }

        public bool IsLocalChaseTarget(Vector3 target) =>
            Vector2.Distance(new Vector2(target.x, target.z),
                new Vector2(playerPos.x, playerPos.z)) < 0.3f;

        // Posisi pemain yang jadi target aggro monster ini.
        public Vector3 AggroTargetFor(Monster m) =>
            Mode == GameMode.CoopHost && partnerPosKnown && m.aggroToPartner
                ? partnerPos : playerPos;

        // Pemain memandang lurus ke monster (untuk aggro karena
        // ketahuan dilihat, walau masih di luar radius deteksi).
        public bool PlayerLookingAt(Monster m, Vector3 fromPos,
            bool fromPartner)
        {
            Vector3 to = m.transform.position - fromPos; to.y = 0f;
            if (to.sqrMagnitude < 0.01f) return true;
            Vector3 fwd;
            if (fromPartner)
            {
                float rad = partnerYawDeg * Mathf.Deg2Rad;
                fwd = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
            }
            else
            {
                if (PlayerCamera == null) return false;
                fwd = PlayerCamera.transform.forward; fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.01f) return false;
                fwd.Normalize();
            }
            return Vector3.Angle(fwd, to) < 12f;
        }

        public bool MonsterSeesPlayer(Monster m, Vector3 target)
        {
            // Terlihat bila dekat, atau pemain menghadap monster
            // (garis pandang virtual). Target kawan di host: anggap
            // terlihat bila dekat saja.
            float dist = Vector2.Distance(
                new Vector2(m.transform.position.x, m.transform.position.z),
                new Vector2(target.x, target.z));
            if (dist < 2.8f) return true;
            if (!IsLocalChaseTarget(target)) return dist < 6f;
            Vector3 to = m.transform.position - playerPos; to.y = 0f;
            Vector3 fwd = PlayerCamera.transform.forward; fwd.y = 0f;
            if (to.sqrMagnitude < 0.01f || fwd.sqrMagnitude < 0.01f)
                return true;
            return Vector3.Angle(fwd, to) < 55f && dist < 13f;
        }

        public float ChaseSpeedMul(Monster m, float dist)
        {
            // Pemain berlari menjauh (langkah cepat berurutan): monster
            // lebih agresif, tapi dibatasi supaya tetap bisa lolos.
            // Hanya saat aggro: pemain berlari menjauh membuat monster
            // sedikit lebih cepat, tapi tidak ada boost jarak jauh —
            // monster yang tertinggal jauh kehilangan jejak dan
            // kembali bersembunyi, bukan datang mengejar dari jauh.
            float mul = 1f;
            if (recentStepRate > 1.6f && dist > 3f) mul = 1.2f;
            return mul;
        }

        // Aba-aba serangan monster: panah arah + suara sebelum damage,
        // terutama penting bila monster di belakang/luar pandangan.
        public void OnMonsterWindup(Monster m)
        {
            if (PlayerCamera == null) return;
            Vector3 to = m.transform.position -
                PlayerCamera.transform.position;
            float bearing = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            monsterDirAngle = Mathf.DeltaAngle(
                PlayerCamera.transform.eulerAngles.y, bearing);
            monsterDirTimer = 1.6f;
            lastAttacker = m;
            Play(hurtClip);
            if (Mathf.Abs(monsterDirAngle) > 60f)
                ShowMessage(MonsterName(m.type) +
                    " menyerang dari " + DirectionWord(monsterDirAngle) +
                    " — berbalik!", 1.6f);
        }

        static string DirectionWord(float relDeg)
        {
            float a = Mathf.Abs(relDeg);
            if (a > 135f) return "belakang";
            if (a > 60f) return relDeg > 0f ? "kanan" : "kiri";
            return "depan";
        }

        public void OnMonsterLostPlayer(Monster m)
        {
            ShowMessage(MonsterName(m.type) +
                " kehilangan jejakmu — dia bersembunyi lagi, cari dia!",
                2.5f);
            ShowKillFeed(MonsterName(m.type) + " bersembunyi lagi");
            Play(powerClip);
        }

        // Monster ketemu pemain: tanda jelas mata menyala (kedip
        // merah), geraman, dan pesan — baru sesudah ini dia menyerang.
        public void OnMonsterAggro(Monster m, bool toPartner)
        {
            m.Flash();
            Play(hurtClip);
            if (vibrateOn) Handheld.Vibrate();
            ShowMessage(toPartner
                ? MonsterName(m.type) + " ketemu kawanmu!"
                : "Ketemu " + MonsterName(m.type) +
                  "! Dia menyerang — jaga jarak!", 2.2f);
            ShowKillFeed("Ketemu " + MonsterName(m.type) + "!");
        }

        public void OnMonsterFoundPlayer(Monster m) =>
            OnMonsterAggro(m, false);

        void SpawnSafeZone()
        {
            ClearSafeZone();
            float ang = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            safeZonePos = new Vector3(
                playerPos.x + Mathf.Cos(ang) * 2.2f, 0.03f,
                playerPos.z + Mathf.Sin(ang) * 2.2f);
            float r = Mathf.Sqrt(safeZonePos.x * safeZonePos.x +
                safeZonePos.z * safeZonePos.z);
            if (r > 5f) { safeZonePos.x *= 5f / r; safeZonePos.z *= 5f / r; }
            safeZoneUntil = Time.time + 25f;
            safeZoneObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            safeZoneObj.name = "SafeZone";
            safeZoneObj.transform.position = safeZonePos;
            safeZoneObj.transform.localScale = new Vector3(3.2f, 0.03f, 3.2f);
            var mat = new Material(UnlitShader());
            mat.color = new Color(0.1f, 0.9f, 0.75f, 0.35f);
            safeZoneObj.GetComponent<Renderer>().material = mat;
            Destroy(safeZoneObj.GetComponent<Collider>());
        }

        void ClearSafeZone()
        {
            if (safeZoneObj != null) Destroy(safeZoneObj);
            safeZoneObj = null;
        }

        public float CurrentYawDelta =>
            Mathf.DeltaAngle(0f, PlayerCamera.transform.eulerAngles.y);

        // ================= AUDIO (sintesis, tanpa file) =================
        void BuildAudio()
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            shootClip = Tone(180f, 0.09f, 0.5f, true);
            hitClip = Tone(520f, 0.06f, 0.35f, false);
            killClip = Tone(880f, 0.18f, 0.4f, false);
            hurtClip = Tone(110f, 0.22f, 0.55f, false);
            powerClip = Tone(1180f, 0.2f, 0.4f, false);
        }

        static AudioClip Tone(float freq, float seconds, float volume, bool noise)
        {
            int rate = 22050;
            int count = Mathf.Max(1, (int)(rate * seconds));
            var data = new float[count];
            var rnd = new System.Random(42);
            for (int i = 0; i < count; i++)
            {
                float t = (float)i / rate;
                float env = 1f - (float)i / count;
                float v = noise
                    ? (float)(rnd.NextDouble() * 2.0 - 1.0)
                    : Mathf.Sin(2f * Mathf.PI * freq * t);
                data[i] = v * volume * env;
            }
            var clip = AudioClip.Create("tone" + freq, count, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        void Play(AudioClip clip)
        {
            if (soundOn && clip != null) audioSource.PlayOneShot(clip);
        }

        // ================= UI =================
        // Spesifikasi HUD Ukkasya: kanvas referensi 1920x1080 landscape,
        // semua uGUI prosedural dari kode, latar navy tembus pandang +
        // outline kontras ganda supaya terbaca di atas kamera terang
        // maupun gelap, zona jempol kanan/kiri, tengah bebas tombol.
        static readonly Color NavyPanel = new Color32(10, 25, 40, 140);
        static readonly Color NavyButton = new Color32(10, 25, 40, 115);
        static readonly Color NavySolid = new Color32(10, 25, 40, 255);
        static readonly Color Teal = new Color32(14, 124, 123, 217);
        static readonly Color TealBright = new Color32(20, 163, 154, 242);
        static readonly Color GreyBlue = new Color32(91, 113, 131, 255);
        static readonly Color TextSoft = new Color32(200, 216, 228, 242);
        static readonly Color HpGreen = new Color32(46, 204, 113, 242);
        static readonly Color HpYellow = new Color32(245, 176, 65, 242);
        static readonly Color HpRed = new Color32(231, 76, 60, 242);
        static readonly Color AimRed = new Color32(255, 59, 48, 255);
        static readonly Color KillYellow = new Color32(255, 214, 10, 255);
        static readonly Color MonsterOrange = new Color32(255, 140, 26, 242);
        static readonly Color BossPurple = new Color32(155, 89, 182, 255);

        static Font UiFont()
        {
            var f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (f == null) f = Resources.GetBuiltinResource<Font>("Arial.ttf");
            return f;
        }

        static void AddOutline(Graphic g, float dist = 2f)
        {
            var o = g.gameObject.AddComponent<Outline>();
            o.effectColor = NavySolid;
            o.effectDistance = new Vector2(dist, -dist);
            o.useGraphicAlpha = false;
        }

        Text MakeText(Transform parent, string text, int size, Color color,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax,
            TextAnchor align = TextAnchor.MiddleCenter, bool bold = false)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.text = text; t.font = UiFont(); t.fontSize = size; t.color = color;
            t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            t.alignment = align; t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            var rt = t.rectTransform;
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin; rt.offsetMax = offsetMax;
            AddOutline(t, size >= 60 ? 3f : 2f);
            return t;
        }

        // Kotak panel anak dengan anchor/pivot/posisi/ukuran eksplisit.
        Image MakeBox(Transform parent, string name, Color color,
            Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size,
            Sprite sprite = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = color;
            img.sprite = sprite;
            img.raycastTarget = false;
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchor; rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return img;
        }

        Button MakeButton(Transform parent, string label, Color bg,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax,
            Action onClick, int fontSize = 34, string subtitle = null)
        {
            var go = new GameObject("Button_" + label);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = bg;
            AddOutline(img, 2f);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.15f, 1.15f, 1.15f, 1f);
            colors.pressedColor = new Color(0.8f, 0.95f, 0.95f, 1f);
            btn.colors = colors;
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin; rt.offsetMax = offsetMax;
            if (subtitle == null)
            {
                MakeText(go.transform, label, fontSize, Color.white,
                    Vector2.zero, Vector2.one, new Vector2(16, 0),
                    new Vector2(-16, 0), TextAnchor.MiddleCenter, true);
            }
            else
            {
                MakeText(go.transform, label, fontSize, Color.white,
                    new Vector2(0f, 0.42f), Vector2.one,
                    new Vector2(28, 0), new Vector2(-16, 0),
                    TextAnchor.MiddleLeft, true);
                MakeText(go.transform, subtitle, 30, TextSoft,
                    Vector2.zero, new Vector2(1f, 0.44f),
                    new Vector2(28, 0), new Vector2(-16, 0),
                    TextAnchor.MiddleLeft);
            }
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            return btn;
        }

        GameObject MakePanel(string name, Color bg)
        {
            var go = new GameObject(name);
            go.transform.SetParent(safeRoot != null ? safeRoot : canvas.transform, false);
            var img = go.AddComponent<Image>();
            img.color = bg;
            img.raycastTarget = bg.a > 0.01f;
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            return go;
        }

        // Tombol bundar zona jempol: area sentuh lebih besar dari visual,
        // ring putih, ikon prosedural + label di bawah ikon.
        Button MakeRoundButton(Transform parent, string label, Sprite icon,
            Color bg, Vector2 anchor, Vector2 center, float visualSize,
            float touchSize, Action onClick, int fontSize,
            out Image fill, out Image iconImg)
        {
            var go = new GameObject("RoundButton_" + label);
            go.transform.SetParent(parent, false);
            var hit = go.AddComponent<Image>();
            hit.color = new Color(0f, 0f, 0f, 0f);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = hit;
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchor; rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = center;
            rt.sizeDelta = new Vector2(touchSize, touchSize);
            fill = MakeBox(go.transform, "Fill", bg,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(visualSize, visualSize),
                HudSprites.Circle);
            MakeBox(go.transform, "Ring", Color.white,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(visualSize, visualSize),
                HudSprites.Ring);
            iconImg = null;
            if (icon != null)
            {
                float iconSize = visualSize * 0.42f;
                iconImg = MakeBox(go.transform, "Icon", Color.white,
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2(0f, visualSize * 0.10f),
                    new Vector2(iconSize, iconSize), icon);
            }
            if (!string.IsNullOrEmpty(label))
                MakeText(go.transform, label, fontSize, Color.white,
                    new Vector2(0f, 0.10f), new Vector2(1f, 0.38f),
                    Vector2.zero, Vector2.zero, TextAnchor.MiddleCenter, true);
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            return btn;
        }

        // Ikon prosedural putih dari Texture2D; warna via Image.color.
        static class HudSprites
        {
            static readonly Dictionary<string, Sprite> Cache =
                new Dictionary<string, Sprite>();

            static Sprite Make(string name, Func<float, float, bool> inside,
                int n = 128)
            {
                if (Cache.TryGetValue(name, out var s)) return s;
                var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
                var px = new Color[n * n];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float u = (x + 0.5f) / n * 2f - 1f;
                        float v = (y + 0.5f) / n * 2f - 1f;
                        px[y * n + x] = inside(u, v)
                            ? Color.white : new Color(1f, 1f, 1f, 0f);
                    }
                tex.SetPixels(px);
                tex.Apply();
                s = Sprite.Create(tex, new Rect(0, 0, n, n),
                    new Vector2(0.5f, 0.5f));
                Cache[name] = s;
                return s;
            }

            static bool InPoly(float x, float y, float[] pts)
            {
                bool inside = false;
                for (int i = 0, j = pts.Length - 2; i < pts.Length; j = i, i += 2)
                {
                    float xi = pts[i], yi = pts[i + 1];
                    float xj = pts[j], yj = pts[j + 1];
                    if ((yi > y) != (yj > y) &&
                        x < (xj - xi) * (y - yi) / (yj - yi) + xi)
                        inside = !inside;
                }
                return inside;
            }

            public static Sprite Circle => Make("circle",
                (u, v) => u * u + v * v <= 0.96f);
            public static Sprite Ring => Make("ring", (u, v) =>
            {
                float d = Mathf.Sqrt(u * u + v * v);
                return d <= 0.98f && d >= 0.86f;
            });
            public static Sprite Triangle => Make("triangle",
                (u, v) => InPoly(u, v,
                    new[] { 0f, 0.92f, -0.82f, -0.72f, 0.82f, -0.72f }));
            public static Sprite Diamond => Make("diamond",
                (u, v) => Mathf.Abs(u) + Mathf.Abs(v) <= 0.9f);
            public static Sprite Heart => Make("heart", (u, v) =>
            {
                float a = (u + 0.38f) * (u + 0.38f) + (v - 0.34f) * (v - 0.34f);
                float b = (u - 0.38f) * (u - 0.38f) + (v - 0.34f) * (v - 0.34f);
                return a <= 0.30f || b <= 0.30f ||
                    InPoly(u, v, new[] { -0.78f, 0.30f, 0.78f, 0.30f, 0f, -0.92f });
            });
            public static Sprite Pause => Make("pause", (u, v) =>
                Mathf.Abs(v) <= 0.62f &&
                ((u >= -0.52f && u <= -0.16f) || (u >= 0.16f && u <= 0.52f)));
            public static Sprite Reload => Make("reload", (u, v) =>
            {
                float d = Mathf.Sqrt(u * u + v * v);
                float ang = Mathf.Atan2(v, u) * Mathf.Rad2Deg;
                bool arc = d >= 0.52f && d <= 0.82f && !(ang > 35f && ang < 115f);
                bool head = InPoly(u, v, new[]
                    { 0.05f, 0.98f, 0.72f, 0.62f, 0.10f, 0.34f });
                return arc || head;
            });
            // Ring bidik + titik: ikon TEMBAK yang mudah dikenali anak.
            public static Sprite Aim => Make("aim", (u, v) =>
            {
                float d = Mathf.Sqrt(u * u + v * v);
                return (d <= 0.9f && d >= 0.68f) || d <= 0.22f;
            });
            public static Sprite Pistol => Make("pistol", (u, v) =>
                InPoly(u, v, new[]
                {
                    -0.88f, 0.42f, 0.86f, 0.42f, 0.86f, 0.08f, 0.30f, 0.08f,
                    0.18f, -0.18f, -0.02f, -0.18f, -0.10f, 0.02f,
                    -0.34f, 0.02f, -0.52f, -0.78f, -0.86f, -0.78f,
                    -0.66f, 0.08f, -0.88f, 0.08f
                }));
            public static Sprite Shotgun => Make("shotgun", (u, v) =>
                InPoly(u, v, new[]
                {
                    -0.94f, 0.34f, 0.94f, 0.34f, 0.94f, 0.10f, 0.42f, 0.10f,
                    0.34f, -0.16f, 0.02f, -0.16f, -0.04f, 0.06f,
                    -0.48f, 0.06f, -0.70f, -0.42f, -0.94f, -0.62f,
                    -0.86f, 0.10f, -0.94f, 0.10f
                }));
            public static Sprite Bullet => Make("bullet", (u, v) =>
                Mathf.Abs(u) <= 0.30f && v >= -0.85f && v <= 0.35f ||
                u * u + (v - 0.35f) * (v - 0.35f) <= 0.09f && v >= 0.35f);
            // Gradien tepi layar untuk vignette damage.
            public static Sprite Vignette
            {
                get
                {
                    if (Cache.TryGetValue("vignette", out var s)) return s;
                    int n = 256;
                    var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
                    var px = new Color[n * n];
                    for (int y = 0; y < n; y++)
                        for (int x = 0; x < n; x++)
                        {
                            float u = Mathf.Abs((x + 0.5f) / n * 2f - 1f);
                            float v = Mathf.Abs((y + 0.5f) / n * 2f - 1f);
                            float edge = Mathf.Max(u, v);
                            float a = Mathf.Clamp01((edge - 0.55f) / 0.45f);
                            px[y * n + x] = new Color(1f, 1f, 1f, a * a);
                        }
                    tex.SetPixels(px);
                    tex.Apply();
                    s = Sprite.Create(tex, new Rect(0, 0, n, n),
                        new Vector2(0.5f, 0.5f));
                    Cache["vignette"] = s;
                    return s;
                }
            }
        }

        Image MakeSlot(int index, float x, out Text label, out Text ammoLabel,
            out Outline border)
        {
            var go = new GameObject("WeaponSlot" + (index + 1));
            go.transform.SetParent(hudPanel.transform, false);
            var img = go.AddComponent<Image>();
            img.color = NavyButton;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.pivot = Vector2.zero;
            rt.anchoredPosition = new Vector2(x, 40f);
            rt.sizeDelta = new Vector2(240f, 130f);
            border = go.AddComponent<Outline>();
            border.effectColor = GreyBlue;
            border.effectDistance = new Vector2(3f, -3f);
            border.useGraphicAlpha = false;
            MakeBox(go.transform, "Icon", Color.white,
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(18f, 12f), new Vector2(96f, 64f),
                index == 0 ? HudSprites.Pistol : HudSprites.Shotgun);
            label = MakeText(go.transform,
                (index + 1) + " " + (index == 0 ? "Pistol" : "Shotgun"),
                30, Color.white,
                new Vector2(0f, 0.55f), Vector2.one,
                new Vector2(112f, 0f), new Vector2(-8f, 0f),
                TextAnchor.MiddleLeft, true);
            ammoLabel = MakeText(go.transform, "", 36, TextSoft,
                Vector2.zero, new Vector2(1f, 0.48f),
                new Vector2(112f, 0f), new Vector2(-8f, 0f),
                TextAnchor.MiddleLeft, true);
            int captured = index;
            btn.onClick.AddListener(() => SelectWeapon(captured));
            return img;
        }

        void SelectWeapon(int index)
        {
            if (!Playing || reloading || weapon == index) return;
            weapon = index;
            ShowMessage(weapon == 0 ? "Pistol" : "Shotgun", 1f);
            RefreshHud();
        }

        // Safe area: notch/punch-hole/gesture bar tidak menutup tombol.
        void ApplySafeArea()
        {
            if (safeRoot == null || Screen.width <= 0 || Screen.height <= 0)
                return;
            Rect sa = Screen.safeArea;
            var rt = safeRoot.GetComponent<RectTransform>();
            Vector2 min = new Vector2(sa.xMin / Screen.width,
                sa.yMin / Screen.height);
            Vector2 max = new Vector2(sa.xMax / Screen.width,
                sa.yMax / Screen.height);
            if (rt.anchorMin != min) rt.anchorMin = min;
            if (rt.anchorMax != max) rt.anchorMax = max;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        void BuildUI()
        {
            if (FindAnyObjectByType<EventSystem>() == null)
            {
                var es = new GameObject("EventSystem");
                es.transform.SetParent(transform, false);
                es.AddComponent<EventSystem>();
#if ENABLE_INPUT_SYSTEM
                es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
#else
                es.AddComponent<StandaloneInputModule>();
#endif
            }
            var canvasGo = new GameObject("Canvas");
            canvasGo.transform.SetParent(transform, false);
            canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f; // match height: tombol konsisten
            canvasGo.AddComponent<GraphicRaycaster>();

            var safeGo = new GameObject("SafeArea");
            safeGo.transform.SetParent(canvas.transform, false);
            safeRoot = safeGo.transform;
            var safeRt = safeGo.AddComponent<RectTransform>();
            safeRt.anchorMin = Vector2.zero; safeRt.anchorMax = Vector2.one;
            safeRt.offsetMin = Vector2.zero; safeRt.offsetMax = Vector2.zero;
            ApplySafeArea();

            // Vignette damage layar penuh (di luar safe area).
            var flashGo = new GameObject("DamageFlash");
            flashGo.transform.SetParent(canvas.transform, false);
            damageFlash = flashGo.AddComponent<Image>();
            damageFlash.sprite = HudSprites.Vignette;
            damageFlash.color = new Color32(192, 57, 43, 0);
            damageFlash.raycastTarget = false;
            var frt = flashGo.GetComponent<RectTransform>();
            frt.anchorMin = Vector2.zero; frt.anchorMax = Vector2.one;
            frt.offsetMin = Vector2.zero; frt.offsetMax = Vector2.zero;

            // --- HUD landscape: tengah bebas tombol ---
            hudPanel = MakePanel("HUD", new Color(0, 0, 0, 0));
            hudPanel.GetComponent<Image>().raycastTarget = false;

            // Crosshair: ring 56 + garis + titik, outline gelap di belakang.
            var crossGo = new GameObject("Crosshair");
            crossGo.transform.SetParent(hudPanel.transform, false);
            crosshairGroup = crossGo.GetComponent<RectTransform>() ??
                crossGo.AddComponent<RectTransform>();
            crosshairGroup.anchorMin = crosshairGroup.anchorMax =
                new Vector2(0.5f, 0.5f);
            crosshairGroup.anchoredPosition = Vector2.zero;
            crosshairGroup.sizeDelta = new Vector2(140f, 140f);
            crosshairParts = new List<Image>();
            var ringDark = MakeBox(crossGo.transform, "RingDark", NavySolid,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(64f, 64f), HudSprites.Ring);
            crosshairRing = MakeBox(crossGo.transform, "Ring", Color.white,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(56f, 56f), HudSprites.Ring);
            crosshairParts.Add(crosshairRing);
            for (int i = 0; i < 4; i++)
            {
                float a = i * 90f * Mathf.Deg2Rad;
                var pos = new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * 47f;
                var size = i % 2 == 0
                    ? new Vector2(5f, 18f) : new Vector2(18f, 5f);
                MakeBox(crossGo.transform, "LineDark", NavySolid,
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    pos, size + new Vector2(4f, 4f));
                crosshairParts.Add(MakeBox(crossGo.transform, "Line",
                    Color.white, new Vector2(0.5f, 0.5f),
                    new Vector2(0.5f, 0.5f), pos, size));
            }
            crosshairParts.Add(MakeBox(crossGo.transform, "Dot", Color.white,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(8f, 8f), HudSprites.Circle));
            ringDark.gameObject.SetActive(true);

            // Hitmarker X + ring kill mengembang.
            var hitGo = new GameObject("Hitmarker");
            hitGo.transform.SetParent(hudPanel.transform, false);
            hitmarkerGroup = hitGo.AddComponent<RectTransform>();
            hitmarkerGroup.anchorMin = hitmarkerGroup.anchorMax =
                new Vector2(0.5f, 0.5f);
            hitmarkerGroup.anchoredPosition = Vector2.zero;
            hitmarkerGroup.sizeDelta = new Vector2(90f, 90f);
            hitmarkerParts = new List<Image>();
            for (int i = 0; i < 4; i++)
            {
                float a = (45f + i * 90f) * Mathf.Deg2Rad;
                var pos = new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * 24f;
                var line = MakeBox(hitGo.transform, "HitLine", Color.white,
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    pos, new Vector2(6f, 26f));
                line.GetComponent<RectTransform>().localRotation =
                    Quaternion.Euler(0f, 0f, -(45f + i * 90f));
                hitmarkerParts.Add(line);
            }
            hitmarkerRing = MakeBox(hitGo.transform, "KillRing", KillYellow,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(60f, 60f), HudSprites.Ring);
            hitGo.SetActive(false);

            // Panah arah: segitiga radius 300, hanya bila sumber di luar
            // bidang pandang tengah (diatur di Update).
            damageDirImg = MakeBox(hudPanel.transform, "DamageDir",
                AimRed, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 300f), new Vector2(64f, 48f),
                HudSprites.Triangle);
            AddOutline(damageDirImg, 2f);
            damageDirImg.color = new Color(AimRed.r, AimRed.g, AimRed.b, 0f);
            monsterDirImg = MakeBox(hudPanel.transform, "MonsterDir",
                MonsterOrange, new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), new Vector2(0f, 300f),
                new Vector2(64f, 48f), HudSprites.Triangle);
            AddOutline(monsterDirImg, 2f);
            monsterDirImg.color = new Color(MonsterOrange.r,
                MonsterOrange.g, MonsterOrange.b, 0f);

            // Kompas atas tengah: panel 640x56, huruf U/T/S/B, tick 15°,
            // penanda beda bentuk (monster belah ketupat, boss ungu+ring,
            // lawan segitiga merah).
            var compassPanel = MakeBox(hudPanel.transform, "Compass",
                NavyPanel, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -28f), new Vector2(640f, 56f));
            compassPanel.raycastTarget = false;
            compassTicks = new List<Image>();
            for (int i = 0; i < 24; i++)
            {
                bool major = i % 6 == 0;
                compassTicks.Add(MakeBox(compassPanel.transform, "Tick",
                    TextSoft, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                    Vector2.zero,
                    new Vector2(3f, major ? 20f : 12f)));
            }
            compassLetters = new Text[4];
            string[] letters = { "U", "T", "S", "B" };
            for (int i = 0; i < 4; i++)
                compassLetters[i] = MakeText(compassPanel.transform,
                    letters[i], 36, Color.white,
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2(-30f, -26f), new Vector2(30f, 26f),
                    TextAnchor.MiddleCenter, true);
            compassMonsterMark = MakeBox(compassPanel.transform,
                "MonsterMark", MonsterOrange, new Vector2(0.5f, 0f),
                new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(30f, 30f), HudSprites.Diamond);
            compassBossMark = MakeBox(compassPanel.transform, "BossMark",
                BossPurple, new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(42f, 42f), HudSprites.Diamond);
            compassOpponentMark = MakeBox(compassPanel.transform,
                "OpponentMark", AimRed, new Vector2(0.5f, 0f),
                new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(32f, 28f), HudSprites.Triangle);
            // Tanda tengah kompas.
            MakeBox(compassPanel.transform, "CenterTick", KillYellow,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                Vector2.zero, new Vector2(5f, 18f));

            // Bar HP lawan/kawan di bawah kompas + nama.
            var oppPanel = MakeBox(hudPanel.transform, "PartnerOpponentHp",
                NavyPanel, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -96f), new Vector2(520f, 72f));
            opponentHpBg = oppPanel;
            opponentNameText = MakeText(oppPanel.transform, "LAWAN", 34,
                Color.white, new Vector2(0f, 0.48f), Vector2.one,
                Vector2.zero, Vector2.zero, TextAnchor.MiddleCenter, true);
            var oppBarBg = MakeBox(oppPanel.transform, "BarBg", NavySolid,
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 10f), new Vector2(480f, 26f));
            opponentHpFill = MakeBox(oppBarBg.transform, "Fill", AimRed,
                Vector2.zero, Vector2.zero, new Vector2(3f, 3f),
                new Vector2(474f, 20f));
            opponentHpFill.type = Image.Type.Filled;
            opponentHpFill.fillMethod = Image.FillMethod.Horizontal;
            var oppFillRt = opponentHpFill.GetComponent<RectTransform>();
            oppFillRt.anchorMin = Vector2.zero;
            oppFillRt.anchorMax = Vector2.one;
            oppFillRt.offsetMin = new Vector2(3f, 3f);
            oppFillRt.offsetMax = new Vector2(-3f, -3f);
            opponentHpBg.gameObject.SetActive(false);

            // Skor/wave panel kiri atas; wave paling menonjol.
            var scorePanel = MakeBox(hudPanel.transform, "ScorePanel",
                NavyPanel, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(40f, -32f), new Vector2(360f, 120f));
            waveText = MakeText(scorePanel.transform, "WAVE 1", 48,
                Color.white, new Vector2(0f, 0.48f), Vector2.one,
                new Vector2(24f, 0f), new Vector2(-12f, 0f),
                TextAnchor.MiddleLeft, true);
            scoreText = MakeText(scorePanel.transform, "Skor 0", 36,
                TextSoft, Vector2.zero, new Vector2(1f, 0.5f),
                new Vector2(24f, 0f), new Vector2(-12f, 0f),
                TextAnchor.MiddleLeft, true);

            // Keadaan monster terdekat + langkah (kejar/sembunyi).
            var statePanel = MakeBox(hudPanel.transform, "StatePanel",
                NavyPanel, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(40f, -164f), new Vector2(520f, 56f));
            stateText = MakeText(statePanel.transform, "", 32,
                Color.white, Vector2.zero, Vector2.one,
                new Vector2(20f, 0f), new Vector2(-12f, 0f),
                TextAnchor.MiddleLeft, true);

            // Kill feed rata kanan di bawah jeda, maks 3 baris.
            var feedPanel = MakeBox(hudPanel.transform, "KillFeedPanel",
                NavyPanel, new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-40f, -150f), new Vector2(520f, 132f));
            killFeedPanel = feedPanel.gameObject;
            killFeedText = MakeText(feedPanel.transform, "", 32,
                Color.white, Vector2.zero, Vector2.one,
                new Vector2(16f, 8f), new Vector2(-20f, -8f),
                TextAnchor.UpperRight, true);
            killFeedPanel.SetActive(false);

            // Banner wave/ronde di 68% tinggi: di atas crosshair.
            var banner = MakeBox(hudPanel.transform, "Banner", NavyPanel,
                new Vector2(0.5f, 0.68f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(1180f, 112f));
            bannerPanel = banner.gameObject;
            messageText = MakeText(banner.transform, "", 72,
                Color.white, Vector2.zero, Vector2.one,
                new Vector2(24f, 0f), new Vector2(-24f, 0f),
                TextAnchor.MiddleCenter, true);
            messageText.resizeTextForBestFit = true;
            messageText.resizeTextMinSize = 30;
            messageText.resizeTextMaxSize = 72;
            bannerPanel.SetActive(false);
            var status = MakeBox(hudPanel.transform, "Status", NavyPanel,
                new Vector2(0.5f, 0.585f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(980f, 58f));
            statusPanel = status.gameObject;
            statusText = MakeText(status.transform, "", 32, TextSoft,
                Vector2.zero, Vector2.one,
                new Vector2(20f, 0f), new Vector2(-20f, 0f),
                TextAnchor.MiddleCenter, true);
            statusPanel.SetActive(false);

            // Bar HP tengah bawah 560x34 + ikon hati + angka.
            MakeBox(hudPanel.transform, "Heart", HpRed,
                new Vector2(0.5f, 0f), new Vector2(1f, 0.5f),
                new Vector2(-296f, 61f), new Vector2(44f, 44f),
                HudSprites.Heart);
            var hpBg = MakeBox(hudPanel.transform, "HpBg", NavyPanel,
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 44f), new Vector2(560f, 34f));
            hpFill = MakeBox(hpBg.transform, "HpFill", HpGreen,
                Vector2.zero, Vector2.zero, new Vector2(3f, 3f),
                new Vector2(554f, 28f));
            hpFill.type = Image.Type.Filled;
            hpFill.fillMethod = Image.FillMethod.Horizontal;
            var hpRt = hpFill.GetComponent<RectTransform>();
            hpRt.anchorMin = Vector2.zero; hpRt.anchorMax = Vector2.one;
            hpRt.offsetMin = new Vector2(3f, 3f);
            hpRt.offsetMax = new Vector2(-3f, -3f);
            hpNumberText = MakeText(hudPanel.transform, "100", 40,
                Color.white, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(292f, 34f), new Vector2(392f, 88f),
                TextAnchor.MiddleLeft, true);

            // Amunisi 84 bold di atas TEMBAK + nama senjata.
            ammoText = MakeText(hudPanel.transform, "12", 84, Color.white,
                new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-560f, 348f), new Vector2(-90f, 452f),
                TextAnchor.MiddleRight, true);
            weaponText = MakeText(hudPanel.transform, "Pistol", 32,
                TextSoft, new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-560f, 452f), new Vector2(-90f, 500f),
                TextAnchor.MiddleRight, true);

            // Slot senjata kiri bawah 240x130.
            slot1Img = MakeSlot(0, 40f, out slot1Text, out slot1Ammo,
                out slot1Border);
            slot2Img = MakeSlot(1, 300f, out slot2Text, out slot2Ammo,
                out slot2Border);

            // Zona jempol kanan: TEMBAK 230, RELOAD 130 gelinding jempol.
            fireButton = MakeRoundButton(hudPanel.transform, "TEMBAK",
                HudSprites.Aim, Teal, new Vector2(1f, 0f),
                new Vector2(-190f, 200f), 230f, 250f, Shoot, 32,
                out fireFill, out fireIcon);
            reloadButton = MakeRoundButton(hudPanel.transform, "RELOAD",
                HudSprites.Reload, NavyButton, new Vector2(1f, 0f),
                new Vector2(-430f, 330f), 130f, 150f, StartReload, 30,
                out reloadFill, out reloadIcon);
            MakeRoundButton(hudPanel.transform, "", HudSprites.Pause,
                NavyButton, new Vector2(1f, 1f),
                new Vector2(-88f, -80f), 96f, 110f, PauseGame, 30,
                out _, out _);
            reviveButton = MakeButton(hudPanel.transform, "REVIVE KAWAN!",
                Teal, new Vector2(0.5f, 0.30f), new Vector2(0.5f, 0.30f),
                new Vector2(-280f, -60f), new Vector2(280f, 60f),
                RevivePartner, 40);
            if (coverButton != null)
                coverButton.gameObject.SetActive(IsVersus && Playing);
            reviveButton.gameObject.SetActive(false);
            coverButton = MakeRoundButton(hudPanel.transform, "LINDUNG",
                HudSprites.Diamond, NavyButton, new Vector2(0f, 0f),
                new Vector2(190f, 360f), 150f, 170f, null, 30,
                out _, out _);
            var coverTrigger = coverButton.gameObject
                .AddComponent<EventTrigger>();
            var downEntry = new EventTrigger.Entry
            { eventID = EventTriggerType.PointerDown };
            downEntry.callback.AddListener(_ => SetCovering(true));
            coverTrigger.triggers.Add(downEntry);
            var upEntry = new EventTrigger.Entry
            { eventID = EventTriggerType.PointerUp };
            upEntry.callback.AddListener(_ => SetCovering(false));
            coverTrigger.triggers.Add(upEntry);
            coverButton.gameObject.SetActive(false);
            cancelButton = MakeButton(hudPanel.transform,
                "BATAL / KEMBALI KE MENU",
                new Color32(150, 45, 38, 230),
                new Vector2(0.5f, 0.30f), new Vector2(0.5f, 0.30f),
                new Vector2(-330f, -60f), new Vector2(330f, 60f),
                ShowMenu, 36);
            cancelButton.gameObject.SetActive(false);

            // --- MENU UTAMA landscape: judul kiri, mode kanan ---
            menuPanel = MakePanel("Menu",
                new Color32(10, 25, 40, 140));
            MakeText(menuPanel.transform, "UKKAZU\nMONST AR", 96,
                Color.white, new Vector2(0f, 0.52f), new Vector2(0.52f, 0.96f),
                new Vector2(80f, 0f), Vector2.zero,
                TextAnchor.MiddleLeft, true);
            MakeText(menuPanel.transform,
                "Monster muncul di ruanganmu lewat kamera HP.\n" +
                "Arahkan bidikan, tekan TEMBAK.\n" +
                "Perhatikan sekelilingmu!",
                34, TextSoft, new Vector2(0f, 0.30f),
                new Vector2(0.52f, 0.52f), new Vector2(80f, 0f),
                Vector2.zero, TextAnchor.MiddleLeft);
            float menuTop = -92f;
            void MenuBtn(string label, string sub, bool primary, Action a)
            {
                MakeButton(menuPanel.transform, label,
                    primary ? Teal : NavyPanel,
                    new Vector2(1f, 1f), new Vector2(1f, 1f),
                    new Vector2(-640f, menuTop - 110f),
                    new Vector2(-80f, menuTop), a, 38, sub);
                menuTop -= 138f;
            }
            MenuBtn("MAIN SENDIRI", "Lawan monster berombak", true,
                () => StartGame(GameMode.Single));
            MenuBtn("BUAT RUANGAN CO-OP", "Berdua lawan monster", false,
                () => StartGame(GameMode.CoopHost));
            MenuBtn("GABUNG CO-OP", "Masuk ruangan kawan", false,
                () => StartGame(GameMode.CoopClient));
            MenuBtn("BUAT RUANGAN PVP", "Tembak-tembakan antar pemain", false,
                () => StartGame(GameMode.VersusHost));
            MenuBtn("GABUNG PVP", "Masuk ruangan lawan", false,
                () => StartGame(GameMode.VersusClient));

            // Kolom IP host untuk gabung (kosong = cari otomatis).
            var ipGo = new GameObject("IpInput");
            ipGo.transform.SetParent(menuPanel.transform, false);
            var ipImg = ipGo.AddComponent<Image>();
            ipImg.color = new Color(1f, 1f, 1f, 0.94f);
            AddOutline(ipImg, 2f);
            ipInput = ipGo.AddComponent<InputField>();
            ipInput.targetGraphic = ipImg;
            var ipRt = ipGo.GetComponent<RectTransform>();
            ipRt.anchorMin = new Vector2(1f, 1f);
            ipRt.anchorMax = new Vector2(1f, 1f);
            ipRt.offsetMin = new Vector2(-640f, menuTop - 100f);
            ipRt.offsetMax = new Vector2(-80f, menuTop);
            var ipText = MakeText(ipGo.transform, "", 38, NavySolid,
                Vector2.zero, Vector2.one, new Vector2(24f, 0f),
                new Vector2(-24f, 0f), TextAnchor.MiddleLeft, true);
            ipText.GetComponent<Outline>().enabled = false;
            var ipPlaceholder = MakeText(ipGo.transform,
                "IP host (kosong = cari otomatis)", 32, GreyBlue,
                Vector2.zero, Vector2.one, new Vector2(24f, 0f),
                new Vector2(-24f, 0f), TextAnchor.MiddleLeft);
            ipPlaceholder.GetComponent<Outline>().enabled = false;
            ipInput.textComponent = ipText;
            ipInput.placeholder = ipPlaceholder;
            ipInput.contentType = InputField.ContentType.Standard;

            MakeButton(menuPanel.transform, "PENGATURAN", NavyPanel,
                new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(80f, 150f), new Vector2(460f, 250f),
                () => OpenSettings(false), 34);
            MakeButton(menuPanel.transform, "CARA MAIN + KEAMANAN", NavyPanel,
                new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(490f, 150f), new Vector2(1010f, 250f),
                () => OpenTutorial(false), 34);

            menuInfoText = MakeText(menuPanel.transform, "", 30, TextSoft,
                new Vector2(0f, 0f), new Vector2(0.55f, 0.30f),
                new Vector2(80f, 36f), new Vector2(-20f, 0f),
                TextAnchor.LowerLeft);

            // --- JEDA: panel tengah, kamera tetap hidup di belakang ---
            pausePanel = MakePanel("Pause",
                new Color32(10, 25, 40, 140));
            var pauseCard = MakeBox(pausePanel.transform, "Card",
                new Color32(10, 25, 40, 184), new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(760f, 700f));
            pauseCard.raycastTarget = true;
            MakeText(pauseCard.transform, "JEDA", 72, Color.white,
                new Vector2(0f, 0.82f), Vector2.one, Vector2.zero,
                Vector2.zero, TextAnchor.MiddleCenter, true);
            pauseInfoText = MakeText(pauseCard.transform, "", 32, TextSoft,
                new Vector2(0f, 0.73f), new Vector2(1f, 0.82f),
                Vector2.zero, Vector2.zero);
            MakeButton(pauseCard.transform, "LANJUTKAN", Teal,
                new Vector2(0f, 1f), new Vector2(1f, 1f),
                new Vector2(80f, -330f), new Vector2(-80f, -210f),
                ResumeGame, 40);
            MakeButton(pauseCard.transform, "ULANGI", NavyPanel,
                new Vector2(0f, 1f), new Vector2(1f, 1f),
                new Vector2(80f, -468f), new Vector2(-80f, -358f),
                () => StartGame(Mode), 38);
            MakeButton(pauseCard.transform, "PENGATURAN", NavyPanel,
                new Vector2(0f, 1f), new Vector2(1f, 1f),
                new Vector2(80f, -596f), new Vector2(-80f, -496f),
                () => OpenSettings(true), 34);
            MakeButton(pauseCard.transform, "KELUAR KE MENU",
                new Color32(150, 45, 38, 200),
                new Vector2(0f, 0f), new Vector2(1f, 0f),
                new Vector2(80f, 36f), new Vector2(-80f, 146f),
                ShowMenu, 38);

            // --- GAME OVER / MENANG ---
            overPanel = MakePanel("GameOver",
                new Color32(10, 25, 40, 140));
            var overCard = MakeBox(overPanel.transform, "Card",
                new Color32(10, 25, 40, 184), new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(1040f, 760f));
            overCard.raycastTarget = true;
            overText = MakeText(overCard.transform, "", 64, Color.white,
                new Vector2(0.05f, 0.42f), new Vector2(0.95f, 0.96f),
                Vector2.zero, Vector2.zero,
                TextAnchor.MiddleCenter, true);
            overText.resizeTextForBestFit = true;
            overText.resizeTextMinSize = 36;
            overText.resizeTextMaxSize = 64;
            MakeButton(overCard.transform, "MAIN LAGI", Teal,
                new Vector2(0f, 0f), new Vector2(1f, 0f),
                new Vector2(180f, 196f), new Vector2(-180f, 316f),
                () => StartGame(Mode), 42);
            MakeButton(overCard.transform, "MENU", NavyPanel,
                new Vector2(0f, 0f), new Vector2(1f, 0f),
                new Vector2(180f, 56f), new Vector2(-180f, 168f),
                ShowMenu, 40);

            BuildSettingsPanel();
            BuildTutorialPanel();
            BuildBreakPanel();
        }

        Button SettingRow(Transform parent, string label, float y, Action a)
        {
            return MakeButton(parent, label, NavyPanel,
                new Vector2(0f, 1f), new Vector2(1f, 1f),
                new Vector2(70f, y - 92f), new Vector2(-70f, y), a, 36);
        }

        void BuildSettingsPanel()
        {
            settingsPanel = MakePanel("Settings",
                new Color32(10, 25, 40, 200));
            var card = MakeBox(settingsPanel.transform, "Card",
                new Color32(10, 25, 40, 230), new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(1180f, 980f));
            card.raycastTarget = true;
            MakeText(card.transform, "PENGATURAN", 64, Color.white,
                new Vector2(0f, 0.90f), Vector2.one, Vector2.zero,
                Vector2.zero, TextAnchor.MiddleCenter, true);
            settingsText = MakeText(card.transform, "", 34, TextSoft,
                new Vector2(0f, 0.80f), new Vector2(1f, 0.90f),
                new Vector2(70f, 0f), new Vector2(-70f, 0f),
                TextAnchor.MiddleLeft, true);
            float y = -190f;
            SettingRow(card.transform, "SENSITIVITAS GYRO  -  /  +", y, () =>
            { gyroSens = gyroSens >= 1.55f ? 0.6f : gyroSens + 0.2f; SaveSettings(); }); y -= 108f;
            SettingRow(card.transform, "SENSITIVITAS SERET  -  /  +", y, () =>
            { dragSens = dragSens >= 1.55f ? 0.6f : dragSens + 0.2f; SaveSettings(); }); y -= 108f;
            SettingRow(card.transform, "UKURAN TOMBOL: KECIL/SEDANG/BESAR", y, () =>
            { buttonSize = (buttonSize + 1) % 3; SaveSettings(); ApplyLayoutSettings(); }); y -= 108f;
            SettingRow(card.transform, "MODE KIDAL: NYALA/MATI", y, () =>
            { leftHanded = !leftHanded; SaveSettings(); ApplyLayoutSettings(); }); y -= 108f;
            SettingRow(card.transform, "DETEKSI LANGKAH: NYALA/MATI", y, () =>
            { stepDetectOn = !stepDetectOn; SaveSettings(); }); y -= 108f;
            SettingRow(card.transform, "GETAR + SUARA: NYALA/MATI", y, () =>
            {
                vibrateOn = !vibrateOn; soundOn = vibrateOn; SaveSettings();
            }); y -= 108f;
            MakeButton(card.transform, "KEMBALI", Teal,
                new Vector2(0f, 0f), new Vector2(1f, 0f),
                new Vector2(70f, 36f), new Vector2(-70f, 146f),
                CloseSettings, 40);
            settingsPanel.SetActive(false);
            RefreshSettingsText();
        }

        void RefreshSettingsText()
        {
            if (settingsText == null) return;
            settingsText.text =
                $"Gyro {gyroSens:0.0}x   Seret {dragSens:0.0}x   " +
                $"Tombol {(buttonSize == 0 ? "Kecil" : buttonSize == 2 ? "Besar" : "Sedang")}\n" +
                $"Kidal {(leftHanded ? "Nyala" : "Mati")}   " +
                $"Langkah {(stepDetectOn ? "Nyala" : "Mati")}   " +
                $"Getar/Suara {(vibrateOn ? "Nyala" : "Mati")}";
        }

        void OpenSettings(bool fromPause)
        {
            settingsFromPause = fromPause;
            RefreshSettingsText();
            settingsPanel.SetActive(true);
            settingsPanel.transform.SetAsLastSibling();
        }

        void CloseSettings()
        {
            settingsPanel.SetActive(false);
            SaveSettings();
        }

        // Ukuran tombol + kidal: cerminkan zona tembak/slot/amunisi.
        void ApplyLayoutSettings()
        {
            float scale = buttonSize == 0 ? 0.85f
                : buttonSize == 2 ? 1.18f : 1f;
            void Place(Button b, float anchorX, float x, float yy)
            {
                if (b == null) return;
                var rt = b.GetComponent<RectTransform>();
                rt.anchorMin = rt.anchorMax = new Vector2(anchorX, 0f);
                rt.anchoredPosition = new Vector2(x, yy);
                rt.localScale = Vector3.one * scale;
            }
            float fireAnchor = leftHanded ? 0f : 1f;
            float slotAnchor = leftHanded ? 1f : 0f;
            float sgn = leftHanded ? 1f : -1f;
            Place(fireButton, fireAnchor, sgn * 190f, 200f);
            Place(reloadButton, fireAnchor, sgn * 430f, 330f);
            void PlaceSlot(Image img, float x)
            {
                if (img == null) return;
                var rt = img.GetComponent<RectTransform>();
                rt.anchorMin = rt.anchorMax = new Vector2(slotAnchor, 0f);
                rt.pivot = new Vector2(slotAnchor, 0f);
                rt.anchoredPosition = new Vector2(
                    leftHanded ? -x : x, 40f);
                rt.localScale = Vector3.one * scale;
            }
            PlaceSlot(slot1Img, 40f);
            PlaceSlot(slot2Img, 300f);
            void PlaceText(Text t, float yMin, float yMax)
            {
                if (t == null) return;
                var rt = t.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(fireAnchor, 0f);
                rt.offsetMin = leftHanded
                    ? new Vector2(90f, yMin) : new Vector2(-560f, yMin);
                rt.offsetMax = leftHanded
                    ? new Vector2(560f, yMax) : new Vector2(-90f, yMax);
                t.alignment = leftHanded
                    ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
            }
            PlaceText(ammoText, 348f, 452f);
            PlaceText(weaponText, 452f, 500f);
        }

        void BuildTutorialPanel()
        {
            tutorialPanel = MakePanel("Tutorial",
                new Color32(10, 25, 40, 215));
            var card = MakeBox(tutorialPanel.transform, "Card",
                new Color32(10, 25, 40, 235), new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(1240f, 820f));
            card.raycastTarget = true;
            tutorialText = MakeText(card.transform, "", 42, Color.white,
                new Vector2(0.06f, 0.30f), new Vector2(0.94f, 0.96f),
                Vector2.zero, Vector2.zero,
                TextAnchor.MiddleCenter, true);
            MakeButton(card.transform, "LANJUT", Teal,
                new Vector2(0f, 0f), new Vector2(1f, 0f),
                new Vector2(180f, 56f), new Vector2(-180f, 176f),
                NextTutorialPage, 42);
            tutorialPanel.SetActive(false);
        }

        void OpenTutorial(bool thenStart)
        {
            tutorialPage = 0;
            ShowTutorialPage();
            tutorialPanel.SetActive(true);
            tutorialPanel.transform.SetAsLastSibling();
        }

        void ShowTutorialPage()
        {
            tutorialText.text = tutorialPage == 0
                ? "CARA MAIN\n\nMonster bersembunyi, KAMU yang mencari!\n" +
                  "1. Kelilingi ruangan pelan-pelan: putar badan +\n" +
                  "melangkah, ikuti kompas dan bunyi petunjuk\n" +
                  "(makin cepat = makin dekat).\n" +
                  "2. Ketemu monster = dia baru menyerang.\n" +
                  "Bidik lingkaran ke dia, tekan TEMBAK besar.\n" +
                  "3. Monster menjaga jarak, tidak menempel —\n" +
                  "jangan dekati terus, tembak dari jarak aman.\n" +
                  "RELOAD bila peluru habis, slot kiri ganti senjata."
                : "KEAMANAN DULU YA\n\n" +
                  "Main di ruangan lapang, jauh dari tangga\n" +
                  "dan barang pecah. Berkeliling mencari monster\n" +
                  "pelan-pelan saja, JANGAN berlari. Berbalik dulu\n" +
                  "dan lihat jalanmu sebelum melangkah.\n" +
                  "Berhenti bila pusing. Anak-anak didampingi.\n" +
                  "PVP: dinding asli BELUM melindungi — tahan tombol\n" +
                  "LINDUNG untuk berlindung virtual (stamina terbatas).\n" +
                  "Turunkan HP saat jeda antar-wave, istirahat sebentar.";
        }

        void NextTutorialPage()
        {
            if (tutorialPage == 0)
            {
                tutorialPage = 1;
                ShowTutorialPage();
                return;
            }
            tutorialPanel.SetActive(false);
            PlayerPrefs.SetInt("UkkazuTutorialSeen", 1);
            PlayerPrefs.Save();
            if (hasPendingMode)
            {
                hasPendingMode = false;
                tutorialBypass = true;
                StartGame(pendingMode);
                tutorialBypass = false;
            }
        }

        void BuildBreakPanel()
        {
            breakPanel = MakePanel("WaveBreak",
                new Color32(10, 25, 40, 120));
            var card = MakeBox(breakPanel.transform, "Card",
                new Color32(10, 25, 40, 215), new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(1040f, 620f));
            card.raycastTarget = true;
            breakText = MakeText(card.transform, "", 48, Color.white,
                new Vector2(0.06f, 0.38f), new Vector2(0.94f, 0.96f),
                Vector2.zero, Vector2.zero,
                TextAnchor.MiddleCenter, true);
            breakButton = MakeButton(card.transform, "LANJUT WAVE BERIKUTNYA",
                Teal, new Vector2(0f, 0f), new Vector2(1f, 0f),
                new Vector2(140f, 56f), new Vector2(-140f, 176f),
                () => EndWaveBreak(true), 40);
            breakPanel.SetActive(false);
        }

        void StartWaveBreak()
        {
            waveBreak = true;
            breakTimer = 10f;
            playerHp = Mathf.Min(100f, playerHp + 15f);
            SpawnSafeZone();
            breakText.text =
                $"WAVE {wave} BERSIH!\n\nSkor {score}   Kill {kills}   HP +15\n" +
                "Turunkan HP sebentar, tarik napas.\n" +
                "Lingkaran hijau = zona aman sesaat.";
            breakButton.gameObject.SetActive(Mode != GameMode.CoopClient);
            breakPanel.SetActive(true);
            breakPanel.transform.SetAsLastSibling();
            if (Mode == GameMode.CoopHost)
                net.Send("BREAK|" + wave + "|" + score);
            RefreshHud();
        }

        void EndWaveBreak(bool announce)
        {
            if (!waveBreak) return;
            waveBreak = false;
            breakPanel.SetActive(false);
            if (Mode == GameMode.CoopClient && !announce) return;
            if (Mode == GameMode.CoopHost)
                net.Send("WAVE|" + (wave + 1));
            NextWave();
        }

        void SetMenuInfo(string s)
        {
            if (menuInfoText != null) menuInfoText.text = s;
        }

        void ShowMessage(string s, float seconds = 2.2f)
        {
            if (messageText != null) messageText.text = s;
            if (bannerPanel != null)
                bannerPanel.SetActive(!string.IsNullOrEmpty(s));
            statusTimer = seconds;
        }

        void RefreshHud()
        {
            if (scoreText == null) return;
            scoreText.text = IsVersus
                ? $"Kamu {versusWins} - {opponentWins} Lawan"
                : "Skor " + score + "   Kill " + kills;
            waveText.text = IsVersus ? "RONDE " + VersusRound
                : "WAVE " + Mathf.Max(1, wave);
            hpFill.fillAmount = Mathf.Clamp01(playerHp / 100f);
            hpFill.color = playerHp >= 50f ? HpGreen
                : playerHp >= 25f ? HpYellow : HpRed;
            if (hpNumberText != null)
                hpNumberText.text = Mathf.Max(0, Mathf.CeilToInt(playerHp)) + "";
            ammoText.text = reloading ? "..."
                : ammo[weapon] + "<size=48> / " + magSize[weapon] + "</size>";
            ammoText.color = ammo[weapon] <= 0 ? HpRed
                : ammo[weapon] <= Mathf.Max(2, magSize[weapon] / 4)
                    ? HpYellow : Color.white;
            if (weaponText != null)
                weaponText.text = reloading ? "Reload..."
                    : weapon == 0 ? "Pistol - Semi" : "Shotgun - Pump";
            if (slot1Ammo != null)
                slot1Ammo.text = ammo[0] + " / " + magSize[0];
            if (slot2Ammo != null)
                slot2Ammo.text = ammo[1] + " / " + magSize[1];
            if (slot1Img != null)
            {
                slot1Img.color = weapon == 0 ? Teal : NavyButton;
                slot1Border.effectColor =
                    weapon == 0 ? Color.white : GreyBlue;
            }
            if (slot2Img != null)
            {
                slot2Img.color = weapon == 1 ? Teal : NavyButton;
                slot2Border.effectColor =
                    weapon == 1 ? Color.white : GreyBlue;
            }
            if (fireFill != null)
                fireFill.color = ammo[weapon] <= 0 || reloading
                    ? new Color32(91, 113, 131, 153) : Teal;
            reviveButton.gameObject.SetActive(
                IsCoop && partnerDowned && !downed && Playing);
            if (opponentHpBg != null)
            {
                bool showPartner = Playing && (IsVersus || IsCoop);
                opponentHpBg.gameObject.SetActive(showPartner);
                if (showPartner)
                {
                    float shown = IsVersus ? opponentHp : partnerHpValue;
                    opponentNameText.text = IsVersus
                        ? "LAWAN  " + Mathf.Max(0, Mathf.CeilToInt(shown))
                        : "KAWAN  " + Mathf.Max(0, Mathf.CeilToInt(shown));
                    opponentHpFill.fillAmount =
                        Mathf.Clamp01(shown / 100f);
                    opponentHpFill.color = IsVersus
                        ? AimRed : new Color32(46, 230, 200, 255);
                }
            }
            if (Playing && IsCoop && partnerDowned)
                statusText.text = "Kawan TUMBANG - revive sebelum terlambat!";
            else if (Playing && !waitingForPeer &&
                     statusText != null &&
                     statusText.text.StartsWith("Kawan TUMBANG"))
                statusText.text = "";
        }


        // ================= ALUR GAME =================
        void BackToMenuWithInfo(string info)
        {
            ShowMenu();
            SetMenuInfo(info);
        }

        void ShowMenu()
        {
            Playing = false;
            waitingForPeer = false;
            sessionGen++; // batalkan timer lama (tumbang dll)
            Time.timeScale = 1f;
            if (cancelButton != null) cancelButton.gameObject.SetActive(false);
            if (statusText != null) statusText.text = "";
            net.StopAll(); // kirim BYE + tutup socket bersih
            ClearField();
            waveBreak = false; ClearSafeZone();
            if (breakPanel != null) breakPanel.SetActive(false);
            if (settingsPanel != null) settingsPanel.SetActive(false);
            if (tutorialPanel != null) tutorialPanel.SetActive(false);
            menuPanel.SetActive(true);
            hudPanel.SetActive(false);
            pausePanel.SetActive(false);
            overPanel.SetActive(false);
            int best = PlayerPrefs.GetInt("UkkazuMonsterBest", 0);
            SetMenuInfo(
                (best > 0 ? $"Skor tertinggi: {best}\n" : "") +
                "Co-op/Versus: 2 HP di Wi-Fi/hotspot yang sama.\n" +
                "Satu HP pilih HOST, HP lain JOIN. Berdiri berdekatan,\n" +
                "hadap arah yang sama saat mulai (co-op) atau saling\n" +
                "berhadapan (versus). Kalau JOIN otomatis tidak ketemu,\n" +
                "isi IP yang tampil di HP host ke kolom IP di atas.");
        }

        void ClearField()
        {
            foreach (var m in monsters.Values)
                if (m != null) Destroy(m.gameObject);
            monsters.Clear();
            foreach (var p in powerUps)
                if (p != null) Destroy(p.gameObject);
            powerUps.Clear();
            if (opponentAvatar != null) Destroy(opponentAvatar);
            opponentAvatar = null;
            if (opponentCoverObj != null) Destroy(opponentCoverObj);
            opponentCoverObj = null;
        }

        void StartGame(GameMode mode)
        {
            // Tutorial + kartu keamanan sekali tampil sebelum main pertama.
            if (!tutorialBypass &&
                PlayerPrefs.GetInt("UkkazuTutorialSeen", 0) == 0)
            {
                pendingMode = mode; hasPendingMode = true;
                OpenTutorial(true);
                return;
            }
            // IP manual harus valid sebelum mulai, jangan diam-diam broadcast.
            string manualIp = ipInput != null ? ipInput.text.Trim() : "";
            if ((mode == GameMode.CoopClient || mode == GameMode.VersusClient) &&
                manualIp.Length > 0 &&
                !System.Net.IPAddress.TryParse(manualIp, out _))
            {
                SetMenuInfo("IP host \"" + manualIp + "\" tidak valid.\n" +
                    "Contoh yang benar: 192.168.1.5 — atau kosongkan kolom IP " +
                    "untuk cari otomatis di Wi-Fi yang sama.");
                return;
            }
            Mode = mode;
            sessionGen++;
            netFailed = false;
            waitingForPeer = false;
            ClearField();
            playerHp = 100f; score = 0; wave = 0; kills = 0;
            lastDamageCause = ""; monsterDamageImmuneUntil = 0f;
            versusWins = 0; opponentWins = 0; opponentHp = 100f;
            nextMonsterId = 1; toSpawn = 0;
            downed = false; partnerDowned = false; gameOverShown = false;
            partnerHpValue = 100f; bossSpawned = false; nextPowerUpId = 1;
            versusInvulnUntil = 0f; downCount = 0;
            covering = false; opponentCovering = false;
            coverStamina = 3f; coverVulnerableUntil = 0f;
            weapon = 0; ammo[0] = magSize[0]; ammo[1] = magSize[1];
            playerPos = new Vector3(0f, 1.6f, 0f);
            partnerPos = playerPos; partnerPosKnown = false;
            stepCount = 0; recentStepRate = 0f;
            waveBreak = false; ClearSafeZone();
            if (breakPanel != null) breakPanel.SetActive(false);
            if (settingsPanel != null) settingsPanel.SetActive(false);
            if (tutorialPanel != null) tutorialPanel.SetActive(false);
            reloading = false; headshotCombo = 0; damageBoostTimer = 0f;
            calibrated = false; yaw = 0f; pitch = 0f;
            menuPanel.SetActive(false);
            overPanel.SetActive(false);
            pausePanel.SetActive(false);
            hudPanel.SetActive(true);
            Time.timeScale = 1f;

            if (mode == GameMode.Single)
            {
                net.StopAll();
                Playing = true;
                NextWave();
                ShowMessage("Wave 1 — perhatikan sekelilingmu!", 3f);
            }
            else if (IsHost)
            {
                Playing = false;
                waitingForPeer = true;
                waitingSince = Time.time;
                net.StartHost(IsVersus ? "versus" : "coop");
                if (netFailed) { BackToMenuWithInfo(
                    "Jaringan LAN gagal dibuka di HP ini. Pastikan Wi-Fi/" +
                    "hotspot menyala, lalu coba lagi."); return; }
                cancelButton.gameObject.SetActive(true);
                ShowMessage("HOST " + (IsVersus ? "VERSUS" : "CO-OP") +
                    " — menunggu HP kedua join...\nIP HP ini: " +
                    string.Join(" / ", LanNetwork.LocalIps()) +
                    "\nHP kedua: JOIN " + (IsVersus ? "VERSUS" : "CO-OP") +
                    " (isi IP ini bila tidak ketemu otomatis)", 600f);
            }
            else
            {
                Playing = false;
                waitingForPeer = true;
                waitingSince = Time.time;
                net.StartClient(manualIp, IsVersus ? "versus" : "coop");
                if (netFailed) { BackToMenuWithInfo(
                    "Jaringan LAN gagal dibuka di HP ini. Pastikan Wi-Fi/" +
                    "hotspot menyala, lalu coba lagi."); return; }
                cancelButton.gameObject.SetActive(true);
                ShowMessage(manualIp.Length > 0
                    ? "Menghubungi host " + manualIp + "...\n" +
                      "Pastikan HP host sudah menekan HOST " +
                      (IsVersus ? "VERSUS" : "CO-OP") + "."
                    : "Mencari host di Wi-Fi/hotspot yang sama...\n" +
                      "Kalau lama tidak ketemu, BATAL lalu isi IP host manual.",
                    600f);
            }
            RefreshHud();
        }

        void BeginMultiplayer()
        {
            Playing = true;
            waitingForPeer = false;
            cancelButton.gameObject.SetActive(false);
            calibrated = false;
            if (IsVersus)
            {
                BuildOpponentAvatar();
                ShowMessage("VERSUS! Tembak avatar lawan.\nPertama menang 3 ronde.", 3.5f);
            }
            else if (IsHost)
            {
                NextWave();
                ShowMessage("CO-OP mulai! Wave 1", 3f);
            }
            else ShowMessage("CO-OP mulai! Host memimpin wave.", 3f);
            RefreshHud();
        }

        void PauseGame()
        {
            if (!Playing) return;
            if (pauseInfoText != null)
                pauseInfoText.text = IsVersus
                    ? $"Ronde {VersusRound}   Skor {versusWins} - {opponentWins}"
                    : $"Skor {score}   Wave {Mathf.Max(1, wave)}   Kill {kills}";
            pausePanel.SetActive(true);
            if (Mode == GameMode.Single) Time.timeScale = 0f;
            else ShowMessage("Multiplayer tetap berjalan saat jeda!", 2.5f);
        }

        void ResumeGame()
        {
            pausePanel.SetActive(false);
            Time.timeScale = 1f;
        }

        void GameOver(string title)
        {
            if (gameOverShown) return;
            gameOverShown = true;
            Playing = false;
            waitingForPeer = false;
            cancelButton.gameObject.SetActive(false);
            statusText.text = "";
            int best = PlayerPrefs.GetInt("UkkazuMonsterBest", 0);
            if (score > best)
            {
                best = score;
                PlayerPrefs.SetInt("UkkazuMonsterBest", best);
                PlayerPrefs.Save();
            }
            overText.text = IsVersus
                ? $"{title}\n\nSkor ronde: {versusWins} - {opponentWins}"
                : $"{title}\n\n{lastDamageCause}\nSkor: {score}\nWave: {wave}   Monster kalah: {kills}\nSkor tertinggi: {best}";
            overPanel.SetActive(true);
            hudPanel.SetActive(false);
        }

        void NextWave()
        {
            wave++;
            bossSpawned = false;
            // Tiap 5 wave: boss Bara + pengawal lebih sedikit.
            toSpawn = wave % 5 == 0 ? 6 : 4 + wave * 2;
            spawnTimer = 0.5f;
            if (wave % 5 == 0)
                ShowMessage("Wave " + wave + " — BOSS BARA bersembunyi jauh... cari dia!", 3.5f);
            else if (wave > 1) ShowMessage("Wave " + wave + " — monster bersembunyi, cari mereka!", 2.5f);
            RefreshHud();
        }

        // ================= MONSTER =================
        // Model Quaternius CC0 (lihat LICENSE-ASET.md). Gagal muat = prosedural.
        static string ModelResource(MonsterType type) =>
            type == MonsterType.Brute ? "Monsters/Guntur_Yeti"
            : type == MonsterType.Runner ? "Monsters/Kilat_Crab"
            : type == MonsterType.Boss ? "Monsters/Bara_Dragon"
            : "Monsters/Senja_Bat";

        static float ModelTargetSize(MonsterType type) =>
            type == MonsterType.Brute ? 2.7f    // Guntur: besar
            : type == MonsterType.Runner ? 1.6f // Kilat: lebar capit
            : type == MonsterType.Boss ? 3.4f   // Bara: paling besar
            : 2.2f;                             // Senja: rentang sayap

        bool TryBuildModelVisual(MonsterType type, GameObject root,
            out float topY, out Transform modelRoot,
            out Transform armature)
        {
            topY = 0f;
            modelRoot = null;
            armature = null;
            try
            {
                string path = ModelResource(type);
                var prefab = Resources.Load<GameObject>(path);
                if (prefab == null)
                {
                    Debug.LogWarning("Model monster tidak ada di Resources: " +
                        path + " — pakai prosedural berwarna.");
                    return false;
                }
                var model = Instantiate(prefab, root.transform);
                model.name = "Model_" + type;
                foreach (var c in model.GetComponentsInChildren<Collider>())
                    Destroy(c);

                var renderers = model.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length == 0) { Destroy(model); return false; }

                // Anti-"hantu" 1: skinned mesh jangan pernah ter-cull.
                // Bounds bawaan FBX tidak mengikuti tulang, jadi badan
                // bisa dianggap di luar kamera dan tidak digambar
                // walau HP bar-nya terlihat (screenshot tes fisik).
                foreach (var r in renderers)
                {
                    r.enabled = true;
                    r.gameObject.SetActive(true);
                    var smr = r as SkinnedMeshRenderer;
                    if (smr != null)
                    {
                        smr.updateWhenOffscreen = true;
                        smr.localBounds = new Bounds(Vector3.zero,
                            Vector3.one * 20f);
                    }
                }

                Bounds bounds = renderers[0].bounds;
                foreach (var r in renderers) bounds.Encapsulate(r.bounds);
                float maxDim = Mathf.Max(bounds.size.x,
                    Mathf.Max(bounds.size.y, bounds.size.z));
                if (maxDim < 0.01f || maxDim > 200f)
                { Destroy(model); return false; }

                // Skala masuk akal + kaki di tanah, tengah di titik monster.
                float factor = Mathf.Clamp(ModelTargetSize(type) / maxDim,
                    0.001f, 100f);
                model.transform.localScale *= factor;
                // Bounds hasil skala dihitung manual (renderer.bounds bisa
                // belum segar di frame yang sama).
                model.transform.localPosition += new Vector3(
                    -bounds.center.x * factor, -bounds.min.y * factor,
                    -bounds.center.z * factor);
                topY = Mathf.Max(0.8f, bounds.size.y * factor);

                // Anti-"hantu" 2: material FBX diganti shader Unlit
                // yang pasti ikut build. Tekstur (Yeti/Crab dari file
                // terpisah atau bawaan material) dan warna diffuse
                // (Senja/Bara) dipertahankan; flash merah tetap jalan
                // lewat material.color.
                var tex = Resources.Load<Texture2D>(path + "_Texture");
                var shader = UnlitShader();
                foreach (var r in renderers)
                {
                    var oldMats = r.sharedMaterials;
                    var newMats = new Material[Mathf.Max(1, oldMats.Length)];
                    for (int i = 0; i < newMats.Length; i++)
                    {
                        var old = i < oldMats.Length ? oldMats[i] : null;
                        Texture mainTex = old != null ? old.mainTexture : null;
                        if (mainTex == null) mainTex = tex;
                        Color tint = Color.white;
                        if (mainTex == null && old != null)
                        {
                            tint = old.color;
                            // Warna nyaris hitam = material kosong;
                            // pakai warna tipe supaya tetap terlihat.
                            if (tint.maxColorComponent < 0.08f)
                                tint = TypeColor(type);
                        }
                        newMats[i] = new Material(shader)
                        {
                            mainTexture = mainTex,
                            color = tint
                        };
                    }
                    r.sharedMaterials = newMats;
                }

                // Validasi hasil akhir: badan harus berukuran wajar dan
                // dekat titik monster, kalau tidak fallback prosedural
                // berwarna lebih baik daripada hantu.
                Bounds after = renderers[0].bounds;
                foreach (var r in renderers) after.Encapsulate(r.bounds);
                float afterMax = Mathf.Max(after.size.x,
                    Mathf.Max(after.size.y, after.size.z));
                Vector3 centerLocal = root.transform.InverseTransformPoint(
                    after.center);
                if (afterMax < 0.3f || centerLocal.magnitude > 6f)
                {
                    Debug.LogWarning("Model monster " + type +
                        " tidak wajar (ukuran " + afterMax +
                        ", pusat " + centerLocal + ") — prosedural.");
                    Destroy(model);
                    return false;
                }

                modelRoot = model.transform;
                // Armature = anak pertama yang punya tulang/renderer;
                // dipaku juga supaya kurva posisi klip tidak menyeret
                // badan menjauh dari root monster.
                foreach (Transform child in model.transform)
                    if (child.GetComponentInChildren<Renderer>(true) != null ||
                        child.name.IndexOf("Armature",
                            StringComparison.OrdinalIgnoreCase) >= 0)
                    { armature = child; break; }

                PlayMoveClip(model, path);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("Model monster gagal, pakai prosedural: " +
                    e.Message);
                return false;
            }
        }

        static Color TypeColor(MonsterType type) =>
            type == MonsterType.Boss ? new Color(0.8f, 0.25f, 0.45f)
            : type == MonsterType.Brute ? new Color(0.9f, 0.95f, 1f)
            : type == MonsterType.Runner ? new Color(1f, 0.55f, 0.2f)
            : new Color(0.6f, 0.4f, 0.95f);

        // Putar klip gerak (Walk/Flying) lewat Animation legacy. Editor
        // postprocessor memaksa import Legacy; bila klip tidak legacy atau
        // tidak ada, model tetap bergerak statis — tidak crash.
        void PlayMoveClip(GameObject model, string path)
        {
            try
            {
                var anim = model.GetComponentInChildren<Animation>();
                var clips = Resources.LoadAll<AnimationClip>(path);
                if (anim == null && clips.Length > 0)
                    anim = model.AddComponent<Animation>();
                if (anim == null) return;
                foreach (var clip in clips)
                {
                    if (clip == null || !clip.legacy) continue;
                    if (anim.GetClip(clip.name) == null)
                        anim.AddClip(clip, clip.name);
                }
                string[] wanted = { "Walk", "Flying", "Fly", "Run", "Idle" };
                foreach (string w in wanted)
                    foreach (AnimationState state in anim)
                        if (state.clip != null && state.clip.legacy &&
                            state.name.IndexOf(w,
                                StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            state.wrapMode = WrapMode.Loop;
                            anim.Play(state.name);
                            return;
                        }
            }
            catch (Exception e)
            {
                Debug.LogWarning("Animasi monster dilewati: " + e.Message);
            }
        }

        GameObject BuildMonsterVisual(MonsterType type)
        {
            var root = new GameObject("Monster_" + type);
            float s = type == MonsterType.Boss ? 1.9f
                : type == MonsterType.Brute ? 1.55f
                : type == MonsterType.Runner ? 0.8f : 1.0f;
            float topY;
            Transform modelRoot, armature;
            bool modelOk = TryBuildModelVisual(type, root, out topY,
                out modelRoot, out armature);
            if (!modelOk)
                topY = BuildProceduralVisual(type, root, s);

            // Hitbox sengaja sedikit lebih besar dari visual: bidikan HP
            // bergoyang, monster harus tetap bisa kena.
            float hitH = Mathf.Max(1.25f, topY);
            var col = root.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0f, hitH * 0.5f, 0f);
            col.radius = Mathf.Max(0.58f, 0.52f * s);
            col.height = hitH;

            // HP bar
            var bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bg.transform.SetParent(root.transform, false);
            bg.transform.localPosition = new Vector3(0f, topY + 0.35f, 0f);
            bg.transform.localScale = new Vector3(0.95f, 0.12f, 0.01f);
            bg.GetComponent<Renderer>().material =
                new Material(UnlitShader()) { color = new Color(0, 0, 0, 0.6f) };
            Destroy(bg.GetComponent<Collider>());
            var bar = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bar.transform.SetParent(bg.transform, false);
            bar.transform.localPosition = new Vector3(0f, 0f, -0.02f);
            bar.transform.localScale = new Vector3(0.9f, 0.09f, 0.01f);
            bar.GetComponent<Renderer>().material =
                new Material(UnlitShader()) { color = new Color(0.3f, 0.95f, 0.35f) };
            Destroy(bar.GetComponent<Collider>());

            var monster = root.AddComponent<Monster>();
            monster.height = hitH;
            monster.SetHpBar(bar.transform, bg.transform);
            if (modelOk) monster.PinModel(modelRoot, armature);
            return root;
        }

        float BuildProceduralVisual(MonsterType type, GameObject root, float s)
        {
            Color bodyColor = type == MonsterType.Boss ? new Color(0.55f, 0.1f, 0.3f)
                : type == MonsterType.Brute ? new Color(0.75f, 0.15f, 0.12f)
                : type == MonsterType.Runner ? new Color(0.95f, 0.5f, 0.1f)
                : new Color(0.5f, 0.2f, 0.75f);

            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, 0.85f * s, 0f);
            body.transform.localScale = new Vector3(0.85f * s, 0.85f * s, 0.85f * s);
            body.GetComponent<Renderer>().material = ColoredMaterial(bodyColor);
            Destroy(body.GetComponent<Collider>());

            var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            head.transform.SetParent(root.transform, false);
            head.transform.localPosition = new Vector3(0f, 1.75f * s, 0.08f);
            head.transform.localScale = Vector3.one * 0.62f * s;
            head.GetComponent<Renderer>().material =
                ColoredMaterial(Color.Lerp(bodyColor, Color.white, 0.25f));
            Destroy(head.GetComponent<Collider>());

            // mata
            foreach (float ex in new[] { -0.14f, 0.14f })
            {
                var eye = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                eye.transform.SetParent(root.transform, false);
                eye.transform.localPosition = new Vector3(ex * s, 1.82f * s, 0.34f * s);
                eye.transform.localScale = Vector3.one * 0.13f * s;
                eye.GetComponent<Renderer>().material = ColoredMaterial(Color.white);
                Destroy(eye.GetComponent<Collider>());
                var pupil = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                pupil.transform.SetParent(root.transform, false);
                pupil.transform.localPosition = new Vector3(ex * s, 1.82f * s, 0.44f * s);
                pupil.transform.localScale = Vector3.one * 0.06f * s;
                pupil.GetComponent<Renderer>().material = ColoredMaterial(Color.black);
                Destroy(pupil.GetComponent<Collider>());
            }
            // tanduk
            foreach (float hx in new[] { -0.24f, 0.24f })
            {
                var horn = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                horn.transform.SetParent(root.transform, false);
                horn.transform.localPosition = new Vector3(hx * s, 2.08f * s, 0f);
                horn.transform.localScale = new Vector3(0.09f * s, 0.28f * s, 0.09f * s);
                horn.transform.localRotation = Quaternion.Euler(0f, 0f, hx < 0 ? 28f : -28f);
                horn.GetComponent<Renderer>().material =
                    ColoredMaterial(new Color(0.92f, 0.85f, 0.6f));
                Destroy(horn.GetComponent<Collider>());
            }
            // sayap flyer
            if (type == MonsterType.Flyer || type == MonsterType.Boss)
            {
                foreach (float wx in new[] { -0.75f, 0.75f })
                {
                    var wing = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    wing.transform.SetParent(root.transform, false);
                    wing.transform.localPosition = new Vector3(wx, 1.35f, -0.1f);
                    wing.transform.localScale = new Vector3(0.95f, 0.05f, 0.45f);
                    wing.transform.localRotation =
                        Quaternion.Euler(0f, 0f, wx < 0 ? -24f : 24f);
                    wing.GetComponent<Renderer>().material =
                        ColoredMaterial(new Color(0.65f, 0.4f, 0.9f));
                    Destroy(wing.GetComponent<Collider>());
                }
            }

            return 2.35f * s;
        }

        Monster SpawnMonster(MonsterType type, Vector3 pos, int forcedId = -1, bool replica = false)
        {
            var go = BuildMonsterVisual(type);
            go.transform.position = pos;
            var m = go.GetComponent<Monster>();
            float hpScale = 1f + (wave - 1) * 0.12f;
            float speedScale = 1f + (wave - 1) * 0.05f;
            m.Setup(forcedId > 0 ? forcedId : nextMonsterId++, type, hpScale, speedScale);
            m.replica = replica;
            m.netTarget = pos;
            monsters[m.id] = m;
            return m;
        }

        void SpawnFromWave()
        {
            // Monster bersembunyi/patroli di titik sekitar area —
            // depan, samping, atau belakang pemain — dan TIDAK datang
            // sendiri. Pemain yang berkeliling mencarinya mengikuti
            // kompas + bunyi petunjuk. Radius spawn lebih jauh dari
            // radius deteksi supaya tidak langsung aggro saat muncul.
            float camYaw = PlayerCamera != null
                ? PlayerCamera.transform.eulerAngles.y * Mathf.Deg2Rad
                : 0f;
            float offset = UnityEngine.Random.Range(-170f, 170f) *
                Mathf.Deg2Rad;
            float angle = camYaw + offset;
            bool bossWave = wave % 5 == 0 && !bossSpawned;
            var type = bossWave ? MonsterType.Boss
                : (MonsterType)UnityEngine.Random.Range(0, 3);
            if (bossWave) bossSpawned = true;
            // Boss bersembunyi lebih jauh, petunjuknya lebih samar.
            float radius = type == MonsterType.Boss
                ? UnityEngine.Random.Range(9.5f, 12f)
                : UnityEngine.Random.Range(7f, 10f);
            float y = type == MonsterType.Flyer ? 0.9f
                : type == MonsterType.Boss ? 0.6f : 0f;
            var pos = new Vector3(playerPos.x + Mathf.Sin(angle) * radius, y,
                playerPos.z + Mathf.Cos(angle) * radius);
            float r = Mathf.Sqrt(pos.x * pos.x + pos.z * pos.z);
            if (r > 11f) { pos.x *= 11f / r; pos.z *= 11f / r; }
            SpawnMonster(type, pos);
        }

        void KillMonster(Monster m, bool headshot)
        {
            int gained = m.scoreValue;
            if (headshot)
            {
                headshotCombo++;
                gained += 25 * headshotCombo;
                ShowMessage("HEADSHOT x" + headshotCombo + "! +" + gained, 1.4f);
            }
            else headshotCombo = 0;
            score += gained;
            kills++;
            Play(killClip);
            ShowHitmarker(true);
            ShowKillFeed(MonsterName(m.type) + " tumbang  +" + gained);
            SpawnPopup(m.transform.position +
                Vector3.up * (m.height + 0.35f), "+" + gained,
                new Color(1f, 0.85f, 0.25f), 0.09f);
            Burst(m.transform.position + Vector3.up * 1.1f,
                m.type == MonsterType.Boss ? new Color(1f, 0.45f, 0.1f)
                : m.type == MonsterType.Brute ? Color.red
                : m.type == MonsterType.Runner ? new Color(1f, 0.6f, 0.1f)
                : new Color(0.7f, 0.4f, 1f));
            if (UnityEngine.Random.value < 0.28f && Mode != GameMode.CoopClient)
                DropPowerUp(m.transform.position);
            monsters.Remove(m.id);
            Destroy(m.gameObject);
            if (IsCoop && IsHost)
                net.Send($"KILL|{m.id}|{score}|{wave}");
            RefreshHud();
        }

        static string MonsterName(MonsterType t) =>
            t == MonsterType.Brute ? "Guntur"
            : t == MonsterType.Runner ? "Kilat"
            : t == MonsterType.Boss ? "BARA" : "Senja";

        void ShowHitmarker(bool kill)
        {
            hitmarkerKill = kill;
            hitmarkerTimer = kill ? 0.35f : 0.25f;
            if (hitmarkerGroup != null)
            {
                hitmarkerGroup.gameObject.SetActive(true);
                hitmarkerGroup.localScale = Vector3.one * 1.3f;
                var c = kill ? KillYellow : Color.white;
                foreach (var part in hitmarkerParts) part.color = c;
                if (hitmarkerRing != null)
                {
                    hitmarkerRing.gameObject.SetActive(kill);
                    hitmarkerRing.color = KillYellow;
                    hitmarkerRing.GetComponent<RectTransform>().sizeDelta =
                        new Vector2(60f, 60f);
                }
            }
        }

        void ShowKillFeed(string label)
        {
            killFeedTimer = 4f;
            killFeedLines.Insert(0, label);
            while (killFeedLines.Count > 3)
                killFeedLines.RemoveAt(killFeedLines.Count - 1);
            if (killFeedText != null)
                killFeedText.text = string.Join("\n", killFeedLines);
            if (killFeedPanel != null) killFeedPanel.SetActive(true);
        }

        void SpawnPopup(Vector3 pos, string label, Color color, float size)
        {
            var go = new GameObject("DamagePopup");
            go.transform.position = pos;
            go.AddComponent<DamagePopup>().Init(label, color, size);
        }

        void SpawnTracer(Vector3 to, bool hitSomething)
        {
            var cam = PlayerCamera.transform;
            Vector3 from = cam.position + cam.right * 0.22f -
                cam.up * 0.22f + cam.forward * 0.6f;
            var go = new GameObject("Tracer");
            go.AddComponent<Tracer>().Init(from, to,
                hitSomething ? new Color(1f, 0.75f, 0.25f, 1f)
                             : new Color(1f, 0.9f, 0.55f, 0.8f));
            // Kilatan moncong kecil.
            var flash = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            flash.transform.position = from;
            flash.transform.localScale = Vector3.one * 0.16f;
            flash.GetComponent<Renderer>().material =
                new Material(UnlitShader()) { color = new Color(1f, 0.8f, 0.3f) };
            Destroy(flash.GetComponent<Collider>());
            var bp = flash.AddComponent<BurstParticle>();
            bp.velocity = cam.forward * 1.5f;
        }

        void Burst(Vector3 pos, Color color, int count = 16)
        {
            for (int i = 0; i < count; i++)
            {
                var p = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                p.transform.position = pos;
                p.transform.localScale = Vector3.one * UnityEngine.Random.Range(0.07f, 0.16f);
                p.GetComponent<Renderer>().material = ColoredMaterial(color);
                Destroy(p.GetComponent<Collider>());
                var bp = p.AddComponent<BurstParticle>();
                bp.velocity = UnityEngine.Random.insideUnitSphere * 2.2f + Vector3.up * 1.6f;
            }
        }

        void DropPowerUp(Vector3 pos)
        {
            string[] kinds = { "medkit", "ammo", "bomb" };
            string kind = kinds[UnityEngine.Random.Range(0, kinds.Length)];
            int id = nextPowerUpId++;
            SpawnPowerUp(kind, new Vector3(pos.x, 1.1f, pos.z), id);
            if (Mode == GameMode.CoopHost)
                net.Send("PU|" + id + "|" + kind + "|" +
                    N(pos.x) + "|" + N(pos.z));
        }

        void SpawnPowerUp(string kind, Vector3 pos, int id)
        {
            foreach (var existing in powerUps)
                if (existing.id == id) return; // sudah ada (duplikat UDP)
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "PowerUp_" + kind;
            go.transform.position = pos;
            go.transform.localScale = Vector3.one * 0.42f;
            Color c = kind == "medkit" ? new Color(0.15f, 0.85f, 0.3f)
                : kind == "ammo" ? new Color(0.95f, 0.8f, 0.15f)
                : new Color(0.9f, 0.15f, 0.15f);
            go.GetComponent<Renderer>().material = ColoredMaterial(c);
            var pu = go.AddComponent<PowerUp>();
            pu.kind = kind;
            pu.id = id;
            powerUps.Add(pu);
            ShowMessage(kind == "medkit" ? "Medkit jatuh! Tembak untuk ambil"
                : kind == "ammo" ? "Amunisi jatuh! Tembak untuk ambil"
                : "BOM jatuh! Tembak untuk meledakkan", 2f);
        }

        void RemovePowerUp(int id)
        {
            for (int i = powerUps.Count - 1; i >= 0; i--)
                if (powerUps[i].id == id)
                {
                    Destroy(powerUps[i].gameObject);
                    powerUps.RemoveAt(i);
                }
        }

        void CollectPowerUp(PowerUp pu)
        {
            Play(powerClip);
            if (Mode == GameMode.CoopClient)
                net.Send("PUCOLLECT|" + pu.id);
            else if (Mode == GameMode.CoopHost)
                net.Send("PUGONE|" + pu.id);
            if (pu.kind == "medkit")
            {
                playerHp = Mathf.Min(100f, playerHp + 35f);
                ShowMessage("+35 HP", 1.6f);
            }
            else if (pu.kind == "ammo")
            {
                ammo[0] = magSize[0]; ammo[1] = magSize[1];
                damageBoostTimer = 12f;
                ShowMessage("Amunisi penuh + damage x2 (12 dtk)!", 2f);
            }
            else
            {
                ShowMessage("BOOM!", 1.6f);
                // Bom hanya mengenai monster dekat ledakan, bukan semua
                // monster di peta (yang jauh tidak terlihat tiba-tiba mati).
                var list = new List<Monster>(monsters.Values);
                foreach (var m in list)
                    if (Vector3.Distance(m.transform.position,
                            pu.transform.position) <= 6f)
                        DamageMonster(m, 60f, false);
            }
            powerUps.Remove(pu);
            Destroy(pu.gameObject);
            RefreshHud();
        }

        // ================= TEMBAK =================
        void SwitchWeapon()
        {
            if (!Playing || reloading) return;
            weapon = 1 - weapon;
            ShowMessage(weapon == 0 ? "Pistol" : "Shotgun", 1f);
            RefreshHud();
        }

        void StartReload()
        {
            if (!Playing || reloading || ammo[weapon] == magSize[weapon]) return;
            reloading = true;
            reloadTimer = reloadTime[weapon];
            RefreshHud();
        }

        void Shoot()
        {
            if (!Playing || downed || shootCooldown > 0f) return;
            if (covering)
            {
                ShowMessage("Sedang berlindung — lepas LINDUNG untuk menembak", 1.2f);
                return;
            }
            if (reloading) return;
            if (ammo[weapon] <= 0) { StartReload(); return; }
            ammo[weapon]--;
            shootCooldown = weaponRate[weapon];
            Play(shootClip);
            if (vibrateOn) Handheld.Vibrate();
            if (ammo[weapon] == 0) StartReload();
            RefreshHud();

            float dmg = weaponDamage[weapon] * (damageBoostTimer > 0f ? 2f : 1f);
            // Titik tembak = persis tengah layar = crosshair.
            Ray ray = PlayerCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            Vector3 endPoint = ray.origin + ray.direction * 30f;
            bool hitSomething = false;

            // SphereCast: peluru "tebal" 0,32 m supaya bidikan yang
            // meleset sedikit dari badan monster tetap dihitung kena.
            if (Physics.SphereCast(ray, 0.32f, out RaycastHit hit, 40f))
            {
                endPoint = hit.point;
                var pu = hit.collider.GetComponent<PowerUp>();
                if (pu != null)
                {
                    hitSomething = true;
                    SpawnTracer(endPoint, true);
                    CollectPowerUp(pu);
                    return;
                }

                if (IsVersus && opponentAvatar != null &&
                    hit.collider.gameObject == opponentAvatar)
                {
                    VersusHitOpponent(dmg, endPoint);
                    return;
                }

                var m = hit.collider.GetComponentInParent<Monster>();
                if (m != null)
                {
                    hitSomething = true;
                    SpawnTracer(endPoint, true);
                    float headY = m.transform.position.y + m.height * 0.72f;
                    DamageMonster(m, dmg, hit.point.y >= headY, hit.point);
                    return;
                }
            }

            // Aim assist versus: avatar lawan dekat garis bidik ikut kena.
            if (IsVersus && opponentAvatar != null &&
                Time.time >= versusInvulnUntil)
            {
                float maxAng = weapon == 1 ? 7f : 4.5f;
                Vector3 center = opponentAvatar.transform.position +
                    Vector3.up * 0.35f;
                if (Vector3.Angle(ray.direction, center - ray.origin) <
                    maxAng)
                {
                    SpawnTracer(center, true);
                    VersusHitOpponent(weapon == 1 ? dmg : dmg * 0.85f,
                        center);
                    return;
                }
            }

            // Aim assist sudut: monster terdekat dari garis bidik ikut
            // kena (pistol 4,5 derajat, shotgun 7 derajat). Ini yang
            // membuat tembakan terasa "nyambung" di HP yang bergoyang.
            if (!IsVersus)
            {
                float maxAngle = weapon == 1 ? 7f : 4.5f;
                Monster best = null;
                float bestAngle = maxAngle;
                Vector3 bestPoint = Vector3.zero;
                foreach (var m in monsters.Values)
                {
                    Vector3 center = m.transform.position +
                        Vector3.up * (m.height * 0.55f);
                    Vector3 to = center - ray.origin;
                    if (to.magnitude > 40f) continue;
                    float ang = Vector3.Angle(ray.direction, to);
                    if (ang < bestAngle)
                    {
                        bestAngle = ang; best = m; bestPoint = center;
                    }
                }
                if (best != null)
                {
                    SpawnTracer(bestPoint, true);
                    float useDmg = weapon == 1 ? dmg : dmg * 0.85f;
                    DamageMonster(best, useDmg, false, bestPoint);
                    return;
                }
            }
            SpawnTracer(endPoint, hitSomething);
        }

        // Tembakan kita kena avatar lawan (versus): efek + kirim VHIT.
        // VHIT membawa arah hadap penembak supaya HP lawan bisa
        // menampilkan indikator arah tembakan.
        void VersusHitOpponent(float dmg, Vector3 at)
        {
            if (Time.time < versusInvulnUntil) return;
            if (opponentCovering)
            {
                // Tembakan mengenai penghalang virtual lawan.
                Play(hitClip);
                Burst(at, new Color(0.6f, 0.85f, 1f), 12);
                SpawnPopup(at + Vector3.up * 0.45f, "TERBLOKIR",
                    new Color(0.6f, 0.85f, 1f), 0.1f);
                ShowKillFeed("Tembakan terblokir lindungan lawan");
                net.Send("VBLOCK|" + VersusRound);
                RefreshHud();
                return;
            }
            opponentHp -= dmg;
            Play(hitClip);
            bool kill = opponentHp <= 0f;
            ShowHitmarker(kill);
            FlashOpponentAvatar();
            Burst(at, new Color(1f, 0.45f, 0.2f), kill ? 22 : 10);
            SpawnPopup(at + Vector3.up * 0.45f,
                "-" + Mathf.RoundToInt(dmg),
                kill ? new Color(1f, 0.3f, 0.2f) : Color.white,
                kill ? 0.12f : 0.09f);
            net.Send("VHIT|" + N0(dmg) + "|" + VersusRound + "|" +
                N(CurrentYawDelta));
            if (kill)
            {
                avatarFallTimer = 1.7f;
                ShowKillFeed("Lawan tumbang!");
                Play(killClip);
            }
            RefreshHud();
        }

        void SetCovering(bool on)
        {
            if (!IsVersus || !Playing || downed) { covering = false; return; }
            if (on && coverStamina > 0.15f) covering = true;
            else if (!on && covering)
            {
                covering = false;
                coverVulnerableUntil = Time.time + 0.4f; // jeda rentan
            }
        }

        void UpdateCover()
        {
            if (!IsVersus) return;
            if (covering)
            {
                coverStamina -= Time.deltaTime;
                if (coverStamina <= 0f)
                {
                    coverStamina = 0f;
                    covering = false;
                    coverVulnerableUntil = Time.time + 0.4f;
                    ShowMessage("Stamina lindung habis!", 1.5f);
                }
            }
            else coverStamina = Mathf.Min(3f,
                coverStamina + Time.deltaTime * (3f / 5f));
        }

        void FlashOpponentAvatar()
        {
            opponentFlashTimer = 0.22f;
            if (opponentRenderers == null) return;
            foreach (var r in opponentRenderers)
                if (r != null)
                    r.material.color = new Color(1f, 0.25f, 0.2f);
        }

        void RestoreOpponentColors()
        {
            if (opponentRenderers == null || opponentColors == null)
                return;
            for (int i = 0; i < opponentRenderers.Length; i++)
                if (opponentRenderers[i] != null)
                    opponentRenderers[i].material.color =
                        opponentColors[i];
        }

        void DamageMonster(Monster m, float dmg, bool headshot,
            Vector3? hitPoint = null)
        {
            if (m == null) return;
            // Menembak monster yang bersembunyi = ketemu: dia aggro
            // ke penembak dan mulai menyerang dari jarak aman.
            if (!m.replica) m.BecomeAggro(this, false, playerPos);
            else { m.aggro = true; m.searching = false; }
            Play(hitClip);
            m.Flash();
            ShowHitmarker(false);
            Vector3 at = hitPoint ?? (m.transform.position +
                Vector3.up * (m.height * 0.6f));
            float dealt = dmg * (headshot ? 2f : 1f);
            Burst(at, headshot ? new Color(1f, 0.85f, 0.2f)
                : new Color(1f, 0.4f, 0.25f), headshot ? 12 : 8);
            SpawnPopup(at + Vector3.up * 0.35f,
                (headshot ? "HEADSHOT " : "") + "-" +
                Mathf.RoundToInt(dealt),
                headshot ? new Color(1f, 0.85f, 0.2f) : Color.white,
                headshot ? 0.1f : 0.08f);
            if (Mode == GameMode.CoopClient)
            {
                // HP resmi di host; efek lokal tetap tampil seketika.
                net.Send("HIT|" + m.id + "|" + N0(dmg) + "|" +
                    (headshot ? "1" : "0"));
                return;
            }
            m.hp -= dealt;
            if (m.hp <= 0f) KillMonster(m, headshot);
            else RefreshHud();
        }

        public void DamagePlayer(float dmg, float? fromAngleDeg = null,
            Vector3? attackerPos = null, Monster attacker = null)
        {
            if (!Playing || downed) return;
            if (waveBreak) return;
            if (attacker != null && PlayerInSafeZoneNow) return;
            if (IsVersus && Time.time < versusInvulnUntil) return;
            if (attacker != null)
            {
                // Jeda kebal singkat sesudah kena monster: damage banyak
                // monster sekaligus tidak menumpuk membunuh seketika.
                if (Time.time < monsterDamageImmuneUntil)
                {
                    // Panah arah tetap diperbarui walau damage ditahan.
                    if (attackerPos.HasValue && PlayerCamera != null)
                    {
                        Vector3 t2 = attackerPos.Value -
                            PlayerCamera.transform.position;
                        monsterDirAngle = Mathf.DeltaAngle(
                            PlayerCamera.transform.eulerAngles.y,
                            Mathf.Atan2(t2.x, t2.z) * Mathf.Rad2Deg);
                        monsterDirTimer = 1.5f;
                        lastAttacker = attacker;
                    }
                    return;
                }
                float rel = 0f;
                if (attackerPos.HasValue && PlayerCamera != null)
                {
                    Vector3 t3 = attackerPos.Value -
                        PlayerCamera.transform.position;
                    rel = Mathf.DeltaAngle(
                        PlayerCamera.transform.eulerAngles.y,
                        Mathf.Atan2(t3.x, t3.z) * Mathf.Rad2Deg);
                }
                bool fromBehind = Mathf.Abs(rel) > 90f;
                // Serangan dari belakang dibatasi + jeda kebal lebih
                // lama: pemain harus sempat berbalik, tidak mati buta.
                if (fromBehind) dmg = Mathf.Min(dmg, 8f);
                monsterDamageImmuneUntil = Time.time +
                    (fromBehind ? 1.1f : 0.65f);
                lastDamageCause = "Kamu tumbang diserang " +
                    MonsterName(attacker.type) + " dari " +
                    DirectionWord(rel) + ".";
            }
            playerHp -= dmg;
            Play(hurtClip);
            if (vibrateOn) Handheld.Vibrate();
            damageFlash.color = new Color32(192, 57, 43, 115);
            if (fromAngleDeg.HasValue)
            {
                hurtDirAngle = fromAngleDeg.Value;
                hurtDirTimer = 0.9f;
            }
            if (attackerPos.HasValue && PlayerCamera != null)
            {
                // Panah alert monster: arah penyerang relatif pandangan
                // (0=depan, +kanan, -kiri, ±180=belakang). Di co-op
                // client, replica monster menyerang lokal sehingga
                // panah ini juga tampil di HP client.
                Vector3 to = attackerPos.Value -
                    PlayerCamera.transform.position;
                float bearing = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                monsterDirAngle = Mathf.DeltaAngle(
                    PlayerCamera.transform.eulerAngles.y, bearing);
                monsterDirTimer = 1.5f;
                lastAttacker = attacker;
            }
            if (hpNumberText != null)
                hpNumberText.color = new Color(1f, 0.35f, 0.3f);
            RefreshHud();
            if (playerHp <= 0f)
            {
                playerHp = 0f;
                if (IsCoop)
                {
                    downed = true;
                    downCount++;
                    net.Send("DOWN");
                    ShowMessage("Kamu tumbang! Tunggu di-revive kawan...", 30f);
                    StartCoroutine(DownedTimer(sessionGen, downCount));
                }
                else if (IsVersus)
                {
                    opponentWins++;
                    net.Send("VROUND|" + (VersusRound - 1));
                    VersusRoundEnd(false);
                }
                else GameOver("GAME OVER");
            }
        }

        IEnumerator DownedTimer(int gen, int count)
        {
            yield return new WaitForSeconds(25f);
            // Hanya timer tumbang terakhir di sesi yang sama yang berlaku.
            if (downed && Playing && gen == sessionGen && count == downCount)
            {
                net.Send("END");
                GameOver("GAME OVER — tidak ter-revive");
            }
        }

        void RevivePartner()
        {
            if (!partnerDowned || !Playing || downed) return;
            partnerDowned = false;
            net.Send("REVIVE");
            ShowMessage("Kawan di-revive!", 2f);
            RefreshHud();
        }

        void VersusRoundEnd(bool iWon)
        {
            RefreshHud();
            if (versusWins >= 3 || opponentWins >= 3)
            {
                if (versusWins >= 3) avatarFallTimer = 1.7f;
                GameOver(versusWins >= 3 ? "KAMU MENANG VERSUS!" : "LAWAN MENANG VERSUS");
                return;
            }
            playerHp = 100f;
            opponentHp = 100f;
            downed = false; partnerDowned = false;
            reloading = false; shootCooldown = 0f;
            versusInvulnUntil = Time.time + 2f; // jeda antar ronde
            ammo[0] = magSize[0]; ammo[1] = magSize[1];
            ShowMessage(iWon
                ? "RONDE UNTUKMU!  " + versusWins + " - " + opponentWins
                : "RONDE UNTUK LAWAN  " + versusWins + " - " +
                  opponentWins + "\nBalas di ronde berikutnya!", 3f);
            ShowKillFeed(iWon ? "Kamu memenangkan ronde"
                : "Lawan memenangkan ronde");
            RefreshHud();
        }

        void BuildOpponentAvatar()
        {
            if (opponentAvatar != null) Destroy(opponentAvatar);
            opponentAvatar = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            opponentAvatar.name = "OpponentAvatar";
            opponentAvatar.transform.localScale = new Vector3(0.85f, 0.95f, 0.85f);
            opponentAvatar.GetComponent<Renderer>().material =
                ColoredMaterial(new Color(0.15f, 0.45f, 0.95f));
            var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            head.transform.SetParent(opponentAvatar.transform, false);
            head.transform.localPosition = new Vector3(0f, 1.05f, 0f);
            head.transform.localScale = Vector3.one * 0.62f;
            head.GetComponent<Renderer>().material =
                ColoredMaterial(new Color(0.95f, 0.8f, 0.65f));
            Destroy(head.GetComponent<Collider>());
            opponentRenderers =
                opponentAvatar.GetComponentsInChildren<Renderer>();
            opponentColors = new Color[opponentRenderers.Length];
            for (int i = 0; i < opponentRenderers.Length; i++)
                opponentColors[i] = opponentRenderers[i].material.color;
            avatarFallTimer = 0f;
            opponentFlashTimer = 0f;
            UpdateOpponentAvatar();
        }

        void UpdateOpponentAvatar()
        {
            if (opponentAvatar == null) return;
            if (avatarFallTimer > 0f)
            {
                // Avatar tumbang: rebah + mengecil selama jeda ronde.
                avatarFallTimer -= Time.deltaTime;
                float t = 1f - Mathf.Clamp01(avatarFallTimer / 1.7f);
                var tr = opponentAvatar.transform;
                tr.rotation = Quaternion.Euler(
                    Mathf.Lerp(0f, 82f, t), tr.eulerAngles.y, 0f);
                tr.position = new Vector3(tr.position.x,
                    Mathf.Lerp(1.05f, 0.45f, t), tr.position.z);
                float sc = Mathf.Lerp(1f, 0.55f, t);
                tr.localScale = new Vector3(0.85f, 0.95f, 0.85f) * sc;
                if (avatarFallTimer <= 0f)
                {
                    tr.localScale = new Vector3(0.85f, 0.95f, 0.85f);
                    RestoreOpponentColors();
                }
                return;
            }
            // Avatar lawan 5 meter di depan titik awal; bergeser mengikuti
            // perubahan arah hadap HP lawan (mengelak dengan bergerak/berputar).
            float ang = -opponentYawDelta * Mathf.Deg2Rad;
            opponentAvatar.transform.position =
                new Vector3(playerPos.x + Mathf.Sin(ang) * 5f, 1.05f,
                    playerPos.z + Mathf.Cos(ang) * 5f);
            opponentAvatar.transform.LookAt(
                new Vector3(playerPos.x, 1.05f, playerPos.z));
            // Avatar merunduk + penghalang virtual saat lawan berlindung.
            var av = opponentAvatar.transform;
            av.localScale = opponentCovering
                ? new Vector3(0.85f, 0.62f, 0.85f)
                : new Vector3(0.85f, 0.95f, 0.85f);
            if (opponentCovering && opponentCoverObj == null)
            {
                opponentCoverObj =
                    GameObject.CreatePrimitive(PrimitiveType.Cube);
                opponentCoverObj.name = "OpponentCover";
                opponentCoverObj.transform.localScale =
                    new Vector3(1.5f, 1.15f, 0.22f);
                opponentCoverObj.GetComponent<Renderer>().material =
                    ColoredMaterial(new Color(0.35f, 0.42f, 0.5f));
                Destroy(opponentCoverObj.GetComponent<Collider>());
            }
            if (opponentCoverObj != null)
            {
                opponentCoverObj.SetActive(opponentCovering);
                if (opponentCovering)
                {
                    Vector3 toward = (playerPos - av.position);
                    toward.y = 0f; toward.Normalize();
                    opponentCoverObj.transform.position =
                        av.position + toward * 0.55f +
                        new Vector3(0f, -0.45f, 0f);
                    opponentCoverObj.transform.LookAt(
                        new Vector3(playerPos.x,
                            opponentCoverObj.transform.position.y,
                            playerPos.z));
                }
            }
        }

        // ================= UPDATE =================
        // Kompas U/T/S/B + penanda beda bentuk; crosshair memerah dan
        // menyusut 56->44 saat membidik monster/lawan.
        void PlaceCompassMark(Image mark, float relDeg, bool show,
            float alphaMul = 1f)
        {
            if (mark == null) return;
            mark.gameObject.SetActive(show);
            if (!show) return;
            float x = Mathf.Clamp(relDeg / 90f, -1f, 1f) * 300f;
            var rt = mark.GetComponent<RectTransform>();
            rt.anchoredPosition = new Vector2(x, 10f);
            var c = mark.color;
            c.a = (Mathf.Abs(relDeg) > 90f ? 0.35f : 1f) * alphaMul;
            mark.color = c;
        }

        void UpdateCompassAndCrosshair()
        {
            if (PlayerCamera == null) return;
            float yawDeg = PlayerCamera.transform.eulerAngles.y;
            if (compassTicks != null)
            {
                for (int i = 0; i < compassTicks.Count; i++)
                {
                    float rel = Mathf.DeltaAngle(yawDeg, i * 15f);
                    var tick = compassTicks[i];
                    bool show = Mathf.Abs(rel) <= 92f;
                    tick.gameObject.SetActive(show);
                    if (show)
                        tick.GetComponent<RectTransform>().anchoredPosition =
                            new Vector2(rel / 90f * 300f, 0f);
                }
                for (int i = 0; i < 4; i++)
                {
                    float rel = Mathf.DeltaAngle(yawDeg, i * 90f);
                    var letter = compassLetters[i];
                    bool show = Mathf.Abs(rel) <= 92f;
                    letter.gameObject.SetActive(show);
                    if (show)
                    {
                        var rt = letter.rectTransform;
                        rt.anchoredPosition =
                            new Vector2(rel / 90f * 300f, 4f);
                    }
                }
            }
            Monster nearest = null, boss = null;
            float bestDist = float.MaxValue;
            foreach (var m in monsters.Values)
            {
                float d = Vector3.Distance(
                    PlayerCamera.transform.position, m.transform.position);
                if (m.type == MonsterType.Boss) boss = m;
                else if (d < bestDist) { bestDist = d; nearest = m; }
            }
            float BearingOf(Vector3 pos)
            {
                Vector3 to = pos - PlayerCamera.transform.position;
                return Mathf.DeltaAngle(yawDeg,
                    Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg);
            }
            // Penanda monster yang belum ketemu tampil samar
            // berkedip (petunjuk arah saja); sesudah ketemu jelas.
            float hiddenAlpha = 0.35f + 0.3f *
                (0.5f + 0.5f * Mathf.Sin(Time.time * 4f));
            PlaceCompassMark(compassMonsterMark,
                nearest != null ? BearingOf(nearest.transform.position) : 0f,
                Playing && !IsVersus && nearest != null,
                nearest != null && nearest.aggro ? 1f : hiddenAlpha);
            PlaceCompassMark(compassBossMark,
                boss != null ? BearingOf(boss.transform.position) : 0f,
                Playing && !IsVersus && boss != null,
                boss != null && boss.aggro ? 1f : hiddenAlpha * 0.8f);
            PlaceCompassMark(compassOpponentMark,
                opponentAvatar != null
                    ? BearingOf(opponentAvatar.transform.position) : 0f,
                Playing && IsVersus && opponentAvatar != null);

            if (crosshairRing != null)
            {
                bool aiming = false;
                Ray ray = PlayerCamera.ViewportPointToRay(
                    new Vector3(0.5f, 0.5f, 0f));
                if (Playing && IsVersus && opponentAvatar != null)
                {
                    Vector3 center = opponentAvatar.transform.position +
                        Vector3.up * 0.35f;
                    aiming = Vector3.Angle(ray.direction,
                        center - ray.origin) < 5f;
                }
                else if (Playing && !IsVersus)
                {
                    foreach (var m in monsters.Values)
                    {
                        Vector3 center = m.transform.position +
                            Vector3.up * (m.height * 0.55f);
                        if (Vector3.Angle(ray.direction,
                                center - ray.origin) < 5f)
                        { aiming = true; break; }
                    }
                }
                var target = aiming ? AimRed : Color.white;
                var current = Color.Lerp(crosshairRing.color, target,
                    14f * Time.deltaTime);
                foreach (var part in crosshairParts) part.color = current;
                var rt = crosshairRing.GetComponent<RectTransform>();
                float size = Mathf.Lerp(rt.sizeDelta.x,
                    aiming ? 44f : 56f, 14f * Time.deltaTime);
                rt.sizeDelta = new Vector2(size, size);
            }
        }

        void UpdateMonsterStateHud()
        {
            if (stateText == null) return;
            if (!Playing || IsVersus)
            {
                stateText.text = !Playing ? ""
                    : covering
                        ? "BERLINDUNG " + coverStamina.ToString("0.0") + " dtk"
                        : opponentCovering
                            ? "Lawan berlindung — tunggu stamina habis!"
                            : "LINDUNG siap " +
                              coverStamina.ToString("0.0") + "/3 dtk";
                stateText.color = covering
                    ? new Color(0.55f, 0.9f, 1f) : Color.white;
                return;
            }
            Monster nearest = null; float best = float.MaxValue;
            foreach (var m in monsters.Values)
            {
                float d = Vector2.Distance(
                    new Vector2(m.transform.position.x, m.transform.position.z),
                    new Vector2(playerPos.x, playerPos.z));
                if (d < best) { best = d; nearest = m; }
            }
            string steps = stepDetectOn ? "   Langkah " + stepCount : "";
            if (PlayerInSafeZoneNow)
                stateText.text = "ZONA AMAN — istirahat" + steps;
            else if (nearest == null)
                stateText.text = waveBreak ? "Jeda — istirahat" + steps
                    : "Mencari monster berikutnya..." + steps;
            else if (!nearest.aggro)
            {
                // Petunjuk hangat/dingin: makin dekat makin panas.
                string warmth = best <= nearest.DetectRadius + 0.7f
                    ? "PANAS! Dia dekat sekali"
                    : best < 7f ? "hangat... makin dekat"
                    : best < 9.5f ? "dingin, kelilingi ruangan"
                    : "dingin sekali, coba arah lain";
                stateText.text = "Mencari monster... " + warmth + steps;
            }
            else if (best < nearest.KeepDistance + 0.4f)
                stateText.text = "AWAS! " + MonsterName(nearest.type) +
                    " menyerang dari " + best.ToString("0.0") +
                    "m — jaga jarak!" + steps;
            else
                stateText.text = "Ketemu " + MonsterName(nearest.type) +
                    "! " + best.ToString("0.0") + "m" + steps;
            stateText.color = nearest != null && nearest.aggro &&
                best < nearest.KeepDistance + 0.4f &&
                !PlayerInSafeZoneNow
                ? new Color(1f, 0.45f, 0.35f) : Color.white;
        }

        // Monster hidup terdekat di luar bidang pandang terlalu lama:
        // petunjuk arah berkala (panah + suara) supaya bisa ditemukan,
        // bukan tiba-tiba menyerang dari belakang tanpa tanda.
        void UpdateUnseenMonsterWarning()
        {
            if (!Playing || IsVersus || waveBreak || PlayerCamera == null)
                return;
            Monster nearest = null; float best = float.MaxValue;
            foreach (var m in monsters.Values)
            {
                float d = Vector3.Distance(m.transform.position,
                    PlayerCamera.transform.position);
                if (d < best) { best = d; nearest = m; }
            }
            if (nearest == null) { unseenWarnTimer = 0f; return; }
            // Bunyi petunjuk pencarian: monster belum ketemu memberi
            // bunyi berkala, makin dekat makin sering (boss lebih
            // samar/jarang). Ini yang memandu pemain berkeliling.
            if (!nearest.aggro)
            {
                searchCueTimer -= Time.deltaTime;
                if (searchCueTimer <= 0f)
                {
                    float interval = Mathf.Clamp(
                        (best - 4f) * 0.35f, 0.7f, 2.6f);
                    if (nearest.type == MonsterType.Boss)
                        interval *= 1.6f;
                    searchCueTimer = interval;
                    Play(hitClip);
                }
            }
            Vector3 to = nearest.transform.position -
                PlayerCamera.transform.position;
            float rel = Mathf.DeltaAngle(
                PlayerCamera.transform.eulerAngles.y,
                Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg);
            if (Mathf.Abs(rel) <= 55f) { unseenWarnTimer = 0f; return; }
            unseenWarnTimer += Time.deltaTime;
            if (unseenWarnTimer > 4f)
            {
                unseenWarnTimer = 0f;
                monsterDirAngle = rel;
                monsterDirTimer = 1.6f;
                lastAttacker = nearest;
                Play(powerClip);
                ShowMessage(nearest.aggro
                    ? MonsterName(nearest.type) + " di " +
                      DirectionWord(rel) + "mu — ikuti panah oranye!"
                    : "Suara monster dari " + DirectionWord(rel) +
                      " — ikuti kompas!", 2f);
            }
        }

        void Update()
        {
            ApplySafeArea();
            UpdateStepDetection();
            UpdateCover();
            UpdateLook();
            UpdateMonsterStateHud();
            UpdateUnseenMonsterWarning();
            UpdateWebcamQuad();
            UpdateCompassAndCrosshair();
            if (hitmarkerTimer > 0f && hitmarkerGroup != null)
            {
                hitmarkerTimer -= Time.deltaTime;
                float total = hitmarkerKill ? 0.35f : 0.25f;
                float t = 1f - Mathf.Clamp01(hitmarkerTimer / total);
                hitmarkerGroup.localScale =
                    Vector3.one * Mathf.Lerp(1.3f, 1f,
                        Mathf.Clamp01(t / 0.28f));
                var c = hitmarkerKill ? KillYellow : Color.white;
                c.a = Mathf.Clamp01(hitmarkerTimer / total);
                foreach (var part in hitmarkerParts) part.color = c;
                if (hitmarkerKill && hitmarkerRing != null)
                {
                    float d = Mathf.Lerp(60f, 110f, t);
                    hitmarkerRing.GetComponent<RectTransform>().sizeDelta =
                        new Vector2(d, d);
                    var rc = KillYellow; rc.a = c.a;
                    hitmarkerRing.color = rc;
                }
                if (hitmarkerTimer <= 0f)
                    hitmarkerGroup.gameObject.SetActive(false);
            }
            if (killFeedTimer > 0f)
            {
                killFeedTimer -= Time.deltaTime;
                if (killFeedTimer <= 0f)
                {
                    killFeedLines.Clear();
                    if (killFeedText != null) killFeedText.text = "";
                    if (killFeedPanel != null)
                        killFeedPanel.SetActive(false);
                }
            }
            if (statusTimer > 0f)
            {
                statusTimer -= Time.deltaTime;
                if (statusTimer <= 0f && messageText != null)
                {
                    messageText.text = "";
                    if (bannerPanel != null)
                        bannerPanel.SetActive(false);
                }
            }
            if (opponentFlashTimer > 0f)
            {
                opponentFlashTimer -= Time.deltaTime;
                if (opponentFlashTimer <= 0f) RestoreOpponentColors();
            }
            if (hurtDirTimer > 0f && damageDirImg != null)
            {
                hurtDirTimer -= Time.deltaTime;
                var rt = damageDirImg.GetComponent<RectTransform>();
                float rad = hurtDirAngle * Mathf.Deg2Rad;
                rt.anchoredPosition = new Vector2(
                    Mathf.Sin(rad) * 300f, Mathf.Cos(rad) * 300f);
                rt.localRotation =
                    Quaternion.Euler(0f, 0f, -hurtDirAngle);
                // Hanya bila penembak di luar bidang pandang tengah.
                var dc = AimRed;
                dc.a = Mathf.Abs(Mathf.DeltaAngle(0f, hurtDirAngle)) <= 35f
                    ? 0f : Mathf.Clamp01(hurtDirTimer / 0.9f) * 0.95f;
                damageDirImg.color = dc;
            }
            if (monsterDirTimer > 0f && monsterDirImg != null)
            {
                monsterDirTimer -= Time.deltaTime;
                float monsterRawAngle = monsterDirAngle;
                bool monsterAbove = false;
                // Ikuti posisi penyerang terakhir selagi masih hidup,
                // supaya panah tetap menunjuk monsternya saat bergerak.
                if (lastAttacker != null && PlayerCamera != null)
                {
                    Vector3 to = lastAttacker.transform.position -
                        PlayerCamera.transform.position;
                    float bearing = Mathf.Atan2(to.x, to.z) *
                        Mathf.Rad2Deg;
                    monsterDirAngle = Mathf.DeltaAngle(
                        PlayerCamera.transform.eulerAngles.y, bearing);
                    monsterRawAngle = monsterDirAngle;
                    monsterAbove = to.y > 1.2f;
                    // Flyer/boss di atas: panah didorong ke atas layar.
                    if (monsterAbove && Mathf.Abs(monsterDirAngle) < 60f)
                        monsterDirAngle *= 0.35f;
                }
                var mrt = monsterDirImg.GetComponent<RectTransform>();
                float mrad = monsterDirAngle * Mathf.Deg2Rad;
                mrt.anchoredPosition = new Vector2(
                    Mathf.Sin(mrad) * 300f, Mathf.Cos(mrad) * 300f);
                mrt.localRotation =
                    Quaternion.Euler(0f, 0f, -monsterDirAngle);
                // Hanya bila monster di luar bidang pandang tengah
                // (atau jauh di atas pandangan: Flyer/boss).
                var mc = MonsterOrange;
                float attackerDist = lastAttacker != null
                    ? Vector3.Distance(lastAttacker.transform.position,
                        PlayerCamera.transform.position) : 99f;
                // Tampil bila di luar bidang pandang tengah, di atas,
                // atau sangat dekat (bisa di bawah/di dalam kamera).
                mc.a = Mathf.Abs(monsterRawAngle) <= 35f && !monsterAbove &&
                        attackerDist > 2.4f
                    ? 0f
                    : Mathf.Clamp01(monsterDirTimer / 1.5f) * 0.95f;
                monsterDirImg.color = mc;
                if (monsterDirTimer <= 0f) lastAttacker = null;
            }
            if (damageFlash != null)
            {
                var c = damageFlash.color;
                c.a = Mathf.Max(0f, c.a - Time.deltaTime * (0.45f / 0.35f));
                // Sekarat: tepi layar berdenyut merah.
                if (Playing && playerHp > 0f && playerHp < 25f && !downed)
                    c.a = Mathf.Max(c.a,
                        0.22f + 0.16f * Mathf.Sin(Time.time * 6f));
                damageFlash.color = c;
                if (hpNumberText != null && c.a <= 0.05f)
                    hpNumberText.color = Color.white;
            }
            if (statusPanel != null)
                statusPanel.SetActive(statusText != null &&
                    !string.IsNullOrEmpty(statusText.text));
            if (reloadIcon != null)
            {
                bool blink = ammo[weapon] <= 0 || reloading;
                var rc = Color.white;
                rc.a = blink
                    ? 0.45f + 0.55f * Mathf.Abs(Mathf.Sin(Time.time * 6f))
                    : 1f;
                reloadIcon.color = rc;
                if (reloadFill != null)
                    reloadFill.color = blink ? Teal : NavyButton;
            }
            if (hpFill != null && playerHp < 25f && Playing)
            {
                var hc = HpRed;
                hc.a = 0.7f + 0.3f *
                    (0.5f + 0.5f * Mathf.Sin(Time.time * 10.5f));
                hpFill.color = hc;
            }
            if (waitingForPeer)
            {
                int waited = Mathf.FloorToInt(Time.time - waitingSince);
                statusText.text = (IsHost
                    ? "Menunggu kawan join... (" + waited + " dtk)  IP: " +
                      LanNetwork.LocalIp()
                    : "Mencari host... (" + waited + " dtk)") +
                    "  |  Wi-Fi/hotspot harus sama";
            }
            if (!Playing) return;

            // Replica client yang tidak lagi dikirim host (KILL hilang di
            // UDP) dibersihkan supaya tidak jadi monster hantu.
            if (Mode == GameMode.CoopClient)
            {
                var stale = new List<int>();
                foreach (var m in monsters.Values)
                    if (Time.time - m.lastNetSeen > 2.5f) stale.Add(m.id);
                foreach (int id in stale)
                {
                    Destroy(monsters[id].gameObject);
                    monsters.Remove(id);
                }
            }

            shootCooldown -= Time.deltaTime;
            damageBoostTimer -= Time.deltaTime;
            if (reloading)
            {
                reloadTimer -= Time.deltaTime;
                if (reloadTimer <= 0f)
                {
                    reloading = false;
                    ammo[weapon] = magSize[weapon];
                    RefreshHud();
                }
            }

            if (waveBreak && Mode != GameMode.CoopClient)
            {
                breakTimer -= Time.deltaTime;
                if (breakText != null && breakTimer > 0f)
                    breakText.text =
                        $"WAVE {wave} BERSIH!\n\nSkor {score}   Kill {kills}   HP +15\n" +
                        "Turunkan HP sebentar, tarik napas.\n" +
                        $"Lanjut otomatis {Mathf.CeilToInt(breakTimer)} dtk " +
                        "atau tekan LANJUT.";
                if (breakTimer <= 0f) EndWaveBreak(true);
            }
            if (safeZoneObj != null && Time.time >= safeZoneUntil)
                ClearSafeZone();

            // Spawning wave (single + host co-op)
            if (!IsVersus && Mode != GameMode.CoopClient && !waveBreak)
            {
                if (toSpawn > 0)
                {
                    spawnTimer -= Time.deltaTime;
                    if (spawnTimer <= 0f && monsters.Count < 8)
                    {
                        spawnTimer = Mathf.Max(0.7f, 2.2f - wave * 0.15f);
                        SpawnFromWave();
                        toSpawn--;
                    }
                }
                else if (monsters.Count == 0 && !waveBreak && wave > 0)
                {
                    intermissionTimer += Time.deltaTime;
                    if (intermissionTimer > 1.2f)
                    {
                        intermissionTimer = 0f;
                        StartWaveBreak();
                    }
                }
            }

            // Sinkronisasi jaringan
            netTimer -= Time.deltaTime;
            if ((IsCoop || IsVersus) && netTimer <= 0f)
            {
                netTimer = 0.1f;
                if (IsCoop && IsHost)
                {
                    var sb = new System.Text.StringBuilder();
                    sb.Append("SCORE|" + score + "|" + wave + "\n");
                    foreach (var m in monsters.Values)
                    {
                        var p = m.transform.position;
                        sb.Append("MON|" + m.id + "|" + (int)m.type + "|" +
                            N(p.x) + "|" + N(p.y) + "|" + N(p.z) + "|" +
                            N0(m.hp) + "|" + N0(m.maxHp) + "|" +
                            (m.aggro ? "1" : "0") + "|" +
                            (m.aggroToPartner ? "1" : "0") + "|" +
                            (m.searching ? "1" : "0") + "\n");
                    }
                    net.Send(sb.ToString());
                }
                if (IsCoop)
                    net.Send("PHP|" + N0(playerHp) + "|" + (downed ? "1" : "0") +
                        "|" + N(playerPos.x) + "|" + N(playerPos.z) +
                        "|" + N(CurrentYawDelta));
                if (IsVersus)
                    net.Send("POS|" + N(CurrentYawDelta) + "|" +
                        N0(playerHp) + "|" + VersusRound + "|" +
                        (covering ? "1" : "0"));
            }
            if (IsVersus) UpdateOpponentAvatar();
        }
    }
}
