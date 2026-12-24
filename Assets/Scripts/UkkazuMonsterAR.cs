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
            { maxHp = 450; speed = 0.35f; damage = 25; scoreValue = 1000; attackRange = 1.9f; }
            else { maxHp = 50; speed = 0.8f; damage = 12; scoreValue = 125; }
            maxHp *= hpScale; hp = maxHp; speed *= speedScale;
            baseY = transform.position.y;
            renderers = GetComponentsInChildren<Renderer>();
            baseColors = new Color[renderers.Length];
            for (int i = 0; i < renderers.Length; i++)
                baseColors[i] = renderers[i].material.color;
        }

        public void SetHpBar(Transform bar, Transform bg) { hpBar = bar; hpBarBg = bg; }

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

            Vector3 playerPos = game.PlayerCamera.transform.position;
            if (replica)
            {
                transform.position = Vector3.Lerp(transform.position, netTarget, 8f * Time.deltaTime);
                FaceTowards(playerPos);
                TryAttack(game, playerPos);
                return;
            }

            Vector3 target = new Vector3(playerPos.x, baseY, playerPos.z);
            float dist = Vector3.Distance(
                new Vector3(transform.position.x, 0, transform.position.z),
                new Vector3(playerPos.x, 0, playerPos.z));

            if (dist > attackRange)
            {
                Vector3 dir = (target - transform.position);
                dir.y = 0f; dir.Normalize();
                if (type == MonsterType.Runner)
                {
                    Vector3 side = new Vector3(-dir.z, 0, dir.x);
                    dir = (dir + side * Mathf.Sin(Time.time * 3f + zigSeed) * 0.7f).normalized;
                }
                Vector3 next = transform.position + dir * speed * Time.deltaTime;
                next.y = baseY + (type == MonsterType.Flyer || type == MonsterType.Boss
                    ? Mathf.Sin(Time.time * 2.5f + zigSeed) * 0.25f : 0f);
                transform.position = next;
                FaceTowards(playerPos);
            }
            else TryAttack(game, playerPos);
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
            float dist = Vector3.Distance(
                new Vector3(transform.position.x, 0, transform.position.z),
                new Vector3(playerPos.x, 0, playerPos.z));
            attackTimer -= Time.deltaTime;
            if (dist <= attackRange + 0.2f && attackTimer <= 0f)
            {
                attackTimer = 1.5f;
                game.DamagePlayer(damage, null, transform.position, this);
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
        // Efek damage PVP: flash avatar, avatar tumbang, indikator arah.
        float opponentFlashTimer, avatarFallTimer, hurtDirTimer, hurtDirAngle;
        float monsterDirTimer, monsterDirAngle;
        Monster lastAttacker;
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
        GameObject menuPanel, hudPanel, pausePanel, overPanel;
        Text scoreText, waveText, ammoText, statusText, messageText, overText, menuInfoText;
        Text crosshairText, hitmarkerText, compassText, killFeedText, weaponText;
        Text slot1Text, slot2Text, hpNumberText;
        Image hpFill, damageFlash, crosshairRing, slot1Img, slot2Img;
        Image opponentHpFill, opponentHpBg;
        Text damageDirText, monsterDirText;
        Button reviveButton, cancelButton;
        InputField ipInput;
        AudioSource audioSource;
        AudioClip shootClip, hitClip, killClip, hurtClip, powerClip;
        bool soundOn = true;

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
            // Landscape penuh ala shooter mobile (PUBG): kunci landscape,
            // autorotate hanya kiri/kanan, portrait mati.
            Screen.orientation = ScreenOrientation.LandscapeLeft;
            Screen.autorotateToPortrait = false;
            Screen.autorotateToPortraitUpsideDown = false;
            Screen.autorotateToLandscapeLeft = true;
            Screen.autorotateToLandscapeRight = true;
            BuildCamera();
            BuildAudio();
            BuildUI();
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

        static Shader UnlitShader()
        {
            var s = Shader.Find("Universal Render Pipeline/Unlit");
            if (s == null) s = Shader.Find("Unlit/Texture");
            if (s == null) s = Shader.Find("Sprites/Default");
            return s;
        }

        static Material ColoredMaterial(Color c)
        {
            var s = Shader.Find("Universal Render Pipeline/Lit");
            if (s == null) s = Shader.Find("Standard");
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
                    bool onButtons =
                        (lastDrag.x > Screen.width * 0.70f &&
                         lastDrag.y < Screen.height * 0.46f) ||
                        (lastDrag.x < Screen.width * 0.32f &&
                         lastDrag.y < Screen.height * 0.22f);
                    if (!onButtons)
                    {
                        yaw += d.x * 0.14f;
                        pitch = Mathf.Clamp(pitch - d.y * 0.14f, -55f, 55f);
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
                float k = 1f - Mathf.Exp(-10f * Time.deltaTime);
                if (Quaternion.Angle(smoothedRot, rot) > 0.04f)
                    smoothedRot = Quaternion.Slerp(smoothedRot, rot, k);
            }
            PlayerCamera.transform.rotation = smoothedRot;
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
        static Font UiFont()
        {
            var f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (f == null) f = Resources.GetBuiltinResource<Font>("Arial.ttf");
            return f;
        }

        Text MakeText(Transform parent, string text, int size, Color color,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax,
            TextAnchor align = TextAnchor.MiddleCenter)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.text = text; t.font = UiFont(); t.fontSize = size; t.color = color;
            t.alignment = align; t.raycastTarget = false;
            var rt = t.rectTransform;
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin; rt.offsetMax = offsetMax;
            return t;
        }

        Button MakeButton(Transform parent, string label, Color bg,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax,
            Action onClick, int fontSize = 30)
        {
            var go = new GameObject("Button_" + label);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = bg;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin; rt.offsetMax = offsetMax;
            MakeText(go.transform, label, fontSize, Color.white,
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            return btn;
        }

        GameObject MakePanel(string name, Color bg)
        {
            var go = new GameObject(name);
            go.transform.SetParent(canvas.transform, false);
            var img = go.AddComponent<Image>();
            img.color = bg;
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            return go;
        }

        // Tombol bundar semi-transparan gaya shooter mobile.
        Button MakeRoundButton(Transform parent, string label, Color bg,
            Vector2 anchor, Vector2 center, float size, Action onClick,
            int fontSize)
        {
            var go = new GameObject("RoundButton_" + label);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = bg;
            img.sprite = CircleSprite();
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchor; rt.anchorMax = anchor;
            rt.anchoredPosition = center;
            rt.sizeDelta = new Vector2(size, size);
            MakeText(go.transform, label, fontSize, Color.white,
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            return btn;
        }

        static Sprite circleSpriteCache;
        static Sprite CircleSprite()
        {
            if (circleSpriteCache != null) return circleSpriteCache;
            int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x - n / 2f) / (n / 2f);
                    float dy = (y - n / 2f) / (n / 2f);
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    px[y * n + x] = new Color(1f, 1f, 1f,
                        Mathf.Clamp01((1f - d) * 24f));
                }
            tex.SetPixels(px);
            tex.Apply();
            circleSpriteCache = Sprite.Create(tex,
                new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
            return circleSpriteCache;
        }

        // Ring crosshair: lingkaran tipis prosedural.
        static Sprite ringSpriteCache;
        static Sprite RingSprite()
        {
            if (ringSpriteCache != null) return ringSpriteCache;
            int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x - n / 2f) / (n / 2f);
                    float dy = (y - n / 2f) / (n / 2f);
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - Mathf.Abs(d - 0.82f) * 18f);
                    px[y * n + x] = new Color(1f, 1f, 1f, a);
                }
            tex.SetPixels(px);
            tex.Apply();
            ringSpriteCache = Sprite.Create(tex,
                new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
            return ringSpriteCache;
        }

        Image MakeSlot(int index, Vector2 center, out Text label)
        {
            var go = new GameObject("WeaponSlot" + (index + 1));
            go.transform.SetParent(hudPanel.transform, false);
            var img = go.AddComponent<Image>();
            img.color = new Color(0f, 0f, 0f, 0.45f);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.anchoredPosition = center;
            rt.sizeDelta = new Vector2(176f, 104f);
            label = MakeText(go.transform,
                index == 0 ? "1  Pistol" : "2  Shotgun", 26, Color.white,
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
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
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            // --- HUD gaya shooter mobile (semi-transparan, landscape) ---
            hudPanel = MakePanel("HUD", new Color(0, 0, 0, 0));
            hudPanel.GetComponent<Image>().raycastTarget = false;

            // Crosshair: ring + garis bidik + titik tengah.
            var ringGo = new GameObject("CrosshairRing");
            ringGo.transform.SetParent(hudPanel.transform, false);
            crosshairRing = ringGo.AddComponent<Image>();
            crosshairRing.sprite = RingSprite();
            crosshairRing.color = new Color(1f, 1f, 1f, 0.85f);
            crosshairRing.raycastTarget = false;
            var ringRt = ringGo.GetComponent<RectTransform>();
            ringRt.anchorMin = ringRt.anchorMax = new Vector2(0.5f, 0.5f);
            ringRt.anchoredPosition = Vector2.zero;
            ringRt.sizeDelta = new Vector2(84f, 84f);
            crosshairText = MakeText(hudPanel.transform, "+", 44,
                new Color(1f, 1f, 1f, 0.95f),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(-40, -40), new Vector2(40, 40));
            // Hitmarker X: putih saat kena, merah saat kill.
            hitmarkerText = MakeText(hudPanel.transform, "X", 40,
                new Color(1f, 1f, 1f, 0f),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(-40, -40), new Vector2(40, 40));

            // Kompas arah di atas tengah.
            compassText = MakeText(hudPanel.transform, "N", 26,
                new Color(1f, 1f, 1f, 0.9f),
                new Vector2(0.32f, 1f), new Vector2(0.68f, 1f),
                new Vector2(0, -52), new Vector2(0, -12));
            // Bar HP lawan (versus saja) di bawah kompas.
            var oppBgGo = new GameObject("OpponentHpBg");
            oppBgGo.transform.SetParent(hudPanel.transform, false);
            opponentHpBg = oppBgGo.AddComponent<Image>();
            opponentHpBg.color = new Color(0, 0, 0, 0.5f);
            opponentHpBg.raycastTarget = false;
            var oppBgRt = oppBgGo.GetComponent<RectTransform>();
            oppBgRt.anchorMin = new Vector2(0.38f, 1f);
            oppBgRt.anchorMax = new Vector2(0.62f, 1f);
            oppBgRt.offsetMin = new Vector2(0, -80);
            oppBgRt.offsetMax = new Vector2(0, -58);
            var oppGo = new GameObject("OpponentHpFill");
            oppGo.transform.SetParent(oppBgGo.transform, false);
            opponentHpFill = oppGo.AddComponent<Image>();
            opponentHpFill.color = new Color(0.95f, 0.35f, 0.25f);
            opponentHpFill.raycastTarget = false;
            opponentHpFill.type = Image.Type.Filled;
            opponentHpFill.fillMethod = Image.FillMethod.Horizontal;
            var oppRt = oppGo.GetComponent<RectTransform>();
            oppRt.anchorMin = Vector2.zero; oppRt.anchorMax = Vector2.one;
            oppRt.offsetMin = new Vector2(3, 3);
            oppRt.offsetMax = new Vector2(-3, -3);
            opponentHpBg.gameObject.SetActive(false);
            // Indikator arah tembakan lawan: panah merah mengelilingi
            // crosshair, menunjuk sisi datangnya tembakan.
            damageDirText = MakeText(hudPanel.transform, "\u25B2", 54,
                new Color(1f, 0.2f, 0.15f, 0f),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(-45, 105), new Vector2(45, 195));
            // Panah alert monster penyerang: lebih kecil + oranye,
            // mengelilingi crosshair menunjuk arah monster yang
            // baru menyerang, supaya pemain tahu harus menoleh ke mana.
            monsterDirText = MakeText(hudPanel.transform, "\u25B2", 36,
                new Color(1f, 0.55f, 0.1f, 0f),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(-30, 88), new Vector2(30, 148));
            // Skor/wave/kill ringkas kiri atas.
            scoreText = MakeText(hudPanel.transform, "Skor 0", 28, Color.white,
                new Vector2(0f, 1f), new Vector2(0.30f, 1f),
                new Vector2(16, -52), new Vector2(0, -12), TextAnchor.MiddleLeft);
            waveText = MakeText(hudPanel.transform, "Wave 1", 24,
                new Color(1f, 0.85f, 0.4f, 0.95f),
                new Vector2(0f, 1f), new Vector2(0.30f, 1f),
                new Vector2(16, -92), new Vector2(0, -54), TextAnchor.MiddleLeft);
            // Kill feed kecil di bawah skor.
            killFeedText = MakeText(hudPanel.transform, "", 24,
                new Color(1f, 0.9f, 0.5f, 0.95f),
                new Vector2(0f, 1f), new Vector2(0.34f, 1f),
                new Vector2(16, -132), new Vector2(0, -94), TextAnchor.MiddleLeft);

            // Banner pesan: di atas tengah, tidak menutupi crosshair lama.
            messageText = MakeText(hudPanel.transform, "", 36,
                new Color(1f, 0.9f, 0.3f),
                new Vector2(0.2f, 0.76f), new Vector2(0.8f, 0.87f),
                Vector2.zero, Vector2.zero);
            statusText = MakeText(hudPanel.transform, "", 24, Color.white,
                new Vector2(0.2f, 0.68f), new Vector2(0.8f, 0.75f),
                Vector2.zero, Vector2.zero);

            // Bar HP pemain di bawah tengah.
            var hpBg = new GameObject("HpBg");
            hpBg.transform.SetParent(hudPanel.transform, false);
            var hpBgImg = hpBg.AddComponent<Image>();
            hpBgImg.color = new Color(0, 0, 0, 0.5f);
            hpBgImg.raycastTarget = false;
            var hpBgRt = hpBg.GetComponent<RectTransform>();
            hpBgRt.anchorMin = new Vector2(0.37f, 0f);
            hpBgRt.anchorMax = new Vector2(0.63f, 0f);
            hpBgRt.offsetMin = new Vector2(0, 26);
            hpBgRt.offsetMax = new Vector2(0, 50);
            var hpGo = new GameObject("HpFill");
            hpGo.transform.SetParent(hpBg.transform, false);
            hpFill = hpGo.AddComponent<Image>();
            hpFill.color = new Color(0.25f, 0.9f, 0.35f);
            hpFill.raycastTarget = false;
            hpFill.type = Image.Type.Filled;
            hpFill.fillMethod = Image.FillMethod.Horizontal;
            var hpRt = hpGo.GetComponent<RectTransform>();
            hpRt.anchorMin = Vector2.zero; hpRt.anchorMax = Vector2.one;
            hpRt.offsetMin = new Vector2(3, 3); hpRt.offsetMax = new Vector2(-3, -3);
            hpNumberText = MakeText(hudPanel.transform, "100", 24, Color.white,
                new Vector2(0.37f, 0f), new Vector2(0.63f, 0f),
                new Vector2(0, 50), new Vector2(0, 80));

            // Amunisi besar kanan bawah + nama senjata/mode.
            ammoText = MakeText(hudPanel.transform, "12", 64, Color.white,
                new Vector2(0.68f, 0f), new Vector2(1f, 0f),
                new Vector2(0, 252), new Vector2(-36, 332),
                TextAnchor.MiddleRight);
            weaponText = MakeText(hudPanel.transform, "Pistol - Semi", 24,
                new Color(1f, 1f, 1f, 0.85f),
                new Vector2(0.68f, 0f), new Vector2(1f, 0f),
                new Vector2(0, 332), new Vector2(-36, 364),
                TextAnchor.MiddleRight);

            // Slot senjata 1/2 di kiri bawah, ketuk untuk ganti.
            slot1Img = MakeSlot(0, new Vector2(112f, 78f), out slot1Text);
            slot2Img = MakeSlot(1, new Vector2(304f, 78f), out slot2Text);

            var flashGo = new GameObject("DamageFlash");
            flashGo.transform.SetParent(hudPanel.transform, false);
            damageFlash = flashGo.AddComponent<Image>();
            damageFlash.color = new Color(1f, 0f, 0f, 0f);
            damageFlash.raycastTarget = false;
            var frt = flashGo.GetComponent<RectTransform>();
            frt.anchorMin = Vector2.zero; frt.anchorMax = Vector2.one;
            frt.offsetMin = Vector2.zero; frt.offsetMax = Vector2.zero;

            // Tombol tembak bundar besar kanan bawah; reload kecil di atasnya.
            MakeRoundButton(hudPanel.transform, "TEMBAK",
                new Color(0.85f, 0.2f, 0.15f, 0.55f),
                new Vector2(1f, 0f), new Vector2(-140f, 150f), 190f, Shoot, 30);
            MakeRoundButton(hudPanel.transform, "RELOAD",
                new Color(0.2f, 0.2f, 0.2f, 0.5f),
                new Vector2(1f, 0f), new Vector2(-302f, 150f), 110f,
                StartReload, 22);
            MakeRoundButton(hudPanel.transform, "II",
                new Color(0f, 0f, 0f, 0.45f),
                new Vector2(1f, 1f), new Vector2(-46f, -46f), 68f,
                PauseGame, 28);
            reviveButton = MakeButton(hudPanel.transform, "REVIVE KAWAN!",
                new Color(0.1f, 0.65f, 0.25f, 0.95f),
                new Vector2(0.5f, 0.32f), new Vector2(0.5f, 0.32f),
                new Vector2(-190, -45), new Vector2(190, 45), RevivePartner, 32);
            reviveButton.gameObject.SetActive(false);
            cancelButton = MakeButton(hudPanel.transform, "BATAL / KEMBALI KE MENU",
                new Color(0.7f, 0.2f, 0.15f, 0.95f),
                new Vector2(0.5f, 0.32f), new Vector2(0.5f, 0.32f),
                new Vector2(-230, -45), new Vector2(230, 45), ShowMenu, 30);
            cancelButton.gameObject.SetActive(false);

            // --- MENU ---
            menuPanel = MakePanel("Menu", new Color(0.03f, 0.08f, 0.14f, 0.88f));
            MakeText(menuPanel.transform, "UKKAZU MONSTER HUNTER AR", 52,
                new Color(1f, 0.75f, 0.2f),
                new Vector2(0.05f, 0.85f), new Vector2(0.95f, 0.98f),
                Vector2.zero, Vector2.zero);
            MakeText(menuPanel.transform,
                "Monster muncul di ruanganmu lewat kamera HP.\n" +
                "Arahkan crosshair, tekan TEMBAK. Perhatikan sekelilingmu!",
                27, Color.white,
                new Vector2(0.15f, 0.75f), new Vector2(0.85f, 0.85f),
                Vector2.zero, Vector2.zero);
            float y = 0.72f;
            void MenuBtn(string label, Color c, Action a)
            {
                MakeButton(menuPanel.transform, label, c,
                    new Vector2(0.28f, y - 0.068f), new Vector2(0.72f, y),
                    Vector2.zero, Vector2.zero, a, 30);
                y -= 0.082f;
            }
            MenuBtn("MAIN SENDIRI", new Color(0.85f, 0.45f, 0.1f), () => StartGame(GameMode.Single));
            MenuBtn("HOST CO-OP (2 HP)", new Color(0.1f, 0.55f, 0.3f), () => StartGame(GameMode.CoopHost));
            MenuBtn("JOIN CO-OP", new Color(0.1f, 0.4f, 0.65f), () => StartGame(GameMode.CoopClient));
            MenuBtn("HOST VERSUS (2 HP)", new Color(0.6f, 0.15f, 0.45f), () => StartGame(GameMode.VersusHost));
            MenuBtn("JOIN VERSUS", new Color(0.45f, 0.2f, 0.6f), () => StartGame(GameMode.VersusClient));

            // input IP opsional untuk join
            var ipGo = new GameObject("IpInput");
            ipGo.transform.SetParent(menuPanel.transform, false);
            var ipImg = ipGo.AddComponent<Image>();
            ipImg.color = new Color(1f, 1f, 1f, 0.92f);
            ipInput = ipGo.AddComponent<InputField>();
            ipInput.targetGraphic = ipImg;
            var ipRt = ipGo.GetComponent<RectTransform>();
            ipRt.anchorMin = new Vector2(0.28f, y - 0.06f);
            ipRt.anchorMax = new Vector2(0.72f, y);
            ipRt.offsetMin = Vector2.zero; ipRt.offsetMax = Vector2.zero;
            var ipText = MakeText(ipGo.transform, "", 28, Color.black,
                Vector2.zero, Vector2.one, new Vector2(14, 0), new Vector2(-14, 0),
                TextAnchor.MiddleLeft);
            ipText.raycastTarget = false;
            var ipPlaceholder = MakeText(ipGo.transform,
                "IP host (kosongkan = cari otomatis di Wi-Fi sama)", 24,
                new Color(0.35f, 0.35f, 0.35f),
                Vector2.zero, Vector2.one, new Vector2(14, 0), new Vector2(-14, 0),
                TextAnchor.MiddleLeft);
            ipInput.textComponent = ipText;
            ipInput.placeholder = ipPlaceholder;
            ipInput.contentType = InputField.ContentType.Standard;
            y -= 0.075f;

            menuInfoText = MakeText(menuPanel.transform, "", 25,
                new Color(0.75f, 0.9f, 1f),
                new Vector2(0.15f, 0.015f), new Vector2(0.85f, y),
                Vector2.zero, Vector2.zero);

            // --- PAUSE ---
            pausePanel = MakePanel("Pause", new Color(0f, 0f, 0f, 0.75f));
            MakeText(pausePanel.transform, "JEDA", 56, Color.white,
                new Vector2(0.1f, 0.68f), new Vector2(0.9f, 0.8f), Vector2.zero, Vector2.zero);
            MakeButton(pausePanel.transform, "LANJUT", new Color(0.1f, 0.55f, 0.3f),
                new Vector2(0.34f, 0.54f), new Vector2(0.66f, 0.62f),
                Vector2.zero, Vector2.zero, ResumeGame, 34);
            MakeButton(pausePanel.transform, "SUARA: NYALA/MATI", new Color(0.3f, 0.3f, 0.3f),
                new Vector2(0.34f, 0.43f), new Vector2(0.66f, 0.51f),
                Vector2.zero, Vector2.zero,
                () => { soundOn = !soundOn; ShowMessage(soundOn ? "Suara nyala" : "Suara mati"); }, 30);
            MakeButton(pausePanel.transform, "KELUAR KE MENU", new Color(0.7f, 0.2f, 0.15f),
                new Vector2(0.34f, 0.32f), new Vector2(0.66f, 0.4f),
                Vector2.zero, Vector2.zero, ShowMenu, 34);

            // --- GAME OVER ---
            overPanel = MakePanel("GameOver", new Color(0.1f, 0.02f, 0.02f, 0.88f));
            overText = MakeText(overPanel.transform, "", 42, Color.white,
                new Vector2(0.07f, 0.5f), new Vector2(0.93f, 0.85f),
                Vector2.zero, Vector2.zero);
            MakeButton(overPanel.transform, "MAIN LAGI", new Color(0.85f, 0.45f, 0.1f),
                new Vector2(0.34f, 0.36f), new Vector2(0.66f, 0.45f),
                Vector2.zero, Vector2.zero, () => StartGame(Mode), 36);
            MakeButton(overPanel.transform, "MENU", new Color(0.3f, 0.3f, 0.3f),
                new Vector2(0.34f, 0.25f), new Vector2(0.66f, 0.34f),
                Vector2.zero, Vector2.zero, ShowMenu, 36);
        }

        void SetMenuInfo(string s)
        {
            if (menuInfoText != null) menuInfoText.text = s;
        }

        void ShowMessage(string s, float seconds = 2.2f)
        {
            if (messageText != null) messageText.text = s;
            statusTimer = seconds;
        }

        void RefreshHud()
        {
            if (scoreText == null) return;
            scoreText.text = IsVersus
                ? $"Kamu {versusWins} - {opponentWins} Lawan"
                : "Skor " + score + "   Kill " + kills;
            waveText.text = IsVersus ? "Versus - ronde " + VersusRound
                : "Wave " + Mathf.Max(1, wave);
            hpFill.fillAmount = Mathf.Clamp01(playerHp / 100f);
            hpFill.color = playerHp > 55f
                ? new Color(0.25f, 0.9f, 0.35f)
                : playerHp > 28f
                    ? new Color(0.95f, 0.8f, 0.2f)
                    : new Color(0.95f, 0.3f, 0.2f);
            if (hpNumberText != null)
                hpNumberText.text = Mathf.Max(0, Mathf.CeilToInt(playerHp)) + "";
            ammoText.text = reloading ? "..."
                : ammo[weapon] + "<size=30> / " + magSize[weapon] + "</size>";
            if (weaponText != null)
                weaponText.text = reloading ? "Reload..."
                    : weapon == 0 ? "Pistol - Semi" : "Shotgun - Pump";
            if (slot1Img != null)
                slot1Img.color = weapon == 0
                    ? new Color(0.9f, 0.65f, 0.1f, 0.65f)
                    : new Color(0f, 0f, 0f, 0.45f);
            if (slot2Img != null)
                slot2Img.color = weapon == 1
                    ? new Color(0.9f, 0.65f, 0.1f, 0.65f)
                    : new Color(0f, 0f, 0f, 0.45f);
            reviveButton.gameObject.SetActive(IsCoop && partnerDowned && !downed && Playing);
            if (Playing && IsCoop)
                statusText.text = partnerDowned
                    ? "Kawan TUMBANG - revive sebelum terlambat!"
                    : "HP kawan: " + Mathf.CeilToInt(partnerHpValue);
            else if (Playing && IsVersus)
                statusText.text = "HP lawan: " +
                    Mathf.Max(0, Mathf.CeilToInt(opponentHp));
            if (opponentHpBg != null)
            {
                opponentHpBg.gameObject.SetActive(Playing && IsVersus);
                if (opponentHpFill != null)
                    opponentHpFill.fillAmount =
                        Mathf.Clamp01(opponentHp / 100f);
            }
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
        }

        void StartGame(GameMode mode)
        {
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
            versusWins = 0; opponentWins = 0; opponentHp = 100f;
            nextMonsterId = 1; toSpawn = 0;
            downed = false; partnerDowned = false; gameOverShown = false;
            partnerHpValue = 100f; bossSpawned = false; nextPowerUpId = 1;
            versusInvulnUntil = 0f; downCount = 0;
            weapon = 0; ammo[0] = magSize[0]; ammo[1] = magSize[1];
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
                : $"{title}\n\nSkor: {score}\nWave: {wave}   Monster kalah: {kills}\nSkor tertinggi: {best}";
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
                ShowMessage("Wave " + wave + " — BOSS BARA si Naga Langit datang!", 3.5f);
            else if (wave > 1) ShowMessage("Wave " + wave + "!", 2.5f);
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

        bool TryBuildModelVisual(MonsterType type, GameObject root, out float topY)
        {
            topY = 0f;
            try
            {
                string path = ModelResource(type);
                var prefab = Resources.Load<GameObject>(path);
                if (prefab == null) return false;
                var model = Instantiate(prefab, root.transform);
                model.name = "Model_" + type;
                foreach (var c in model.GetComponentsInChildren<Collider>())
                    Destroy(c);

                var renderers = model.GetComponentsInChildren<Renderer>();
                if (renderers.Length == 0) { Destroy(model); return false; }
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

                // Tekstur terpisah (Yeti/Crab) bila material FBX kosong.
                var tex = Resources.Load<Texture2D>(path + "_Texture");
                if (tex != null)
                    foreach (var r in renderers)
                        if (r.material.mainTexture == null)
                            r.material.mainTexture = tex;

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
            if (!TryBuildModelVisual(type, root, out topY))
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
            float angle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            float radius = UnityEngine.Random.Range(4.5f, 7.5f);
            bool bossWave = wave % 5 == 0 && !bossSpawned;
            var type = bossWave ? MonsterType.Boss
                : (MonsterType)UnityEngine.Random.Range(0, 3);
            if (bossWave) bossSpawned = true;
            float y = type == MonsterType.Flyer ? 0.9f
                : type == MonsterType.Boss ? 0.6f : 0f;
            var pos = new Vector3(Mathf.Cos(angle) * radius, y, Mathf.Sin(angle) * radius);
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
            hitmarkerTimer = kill ? 0.35f : 0.18f;
            if (hitmarkerText != null)
                hitmarkerText.color = kill
                    ? new Color(1f, 0.25f, 0.2f, 1f)
                    : new Color(1f, 1f, 1f, 1f);
        }

        void ShowKillFeed(string label)
        {
            killFeedTimer = 2.6f;
            if (killFeedText != null) killFeedText.text = label;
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
                var list = new List<Monster>(monsters.Values);
                foreach (var m in list)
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
            if (reloading) return;
            if (ammo[weapon] <= 0) { StartReload(); return; }
            ammo[weapon]--;
            shootCooldown = weaponRate[weapon];
            Play(shootClip);
            if (soundOn) Handheld.Vibrate();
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
            if (IsVersus && Time.time < versusInvulnUntil) return;
            playerHp -= dmg;
            Play(hurtClip);
            if (soundOn) Handheld.Vibrate();
            damageFlash.color = new Color(1f, 0f, 0f,
                IsVersus ? 0.5f : 0.38f);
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
                new Vector3(Mathf.Sin(ang) * 5f, 1.05f, Mathf.Cos(ang) * 5f);
            opponentAvatar.transform.LookAt(
                new Vector3(0f, 1.05f, 0f));
        }

        // ================= UPDATE =================
        // Kompas arah + crosshair memerah/menyempit saat membidik monster.
        void UpdateCompassAndCrosshair()
        {
            if (compassText != null && PlayerCamera != null)
            {
                float yawDeg = PlayerCamera.transform.eulerAngles.y;
                string[] dirs = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
                int idx = Mathf.RoundToInt(yawDeg / 45f) % 8;
                string label = dirs[idx] + "  " +
                    Mathf.RoundToInt(yawDeg) + "\u00B0";
                // Penanda monster terdekat relatif arah hadap.
                Monster nearest = null;
                float bestDist = float.MaxValue;
                foreach (var m in monsters.Values)
                {
                    float d = Vector3.Distance(
                        PlayerCamera.transform.position, m.transform.position);
                    if (d < bestDist) { bestDist = d; nearest = m; }
                }
                if (IsVersus && opponentAvatar != null && Playing)
                {
                    Vector3 to = opponentAvatar.transform.position -
                        PlayerCamera.transform.position;
                    float bearing = Mathf.Atan2(to.x, to.z) *
                        Mathf.Rad2Deg;
                    float rel = Mathf.DeltaAngle(yawDeg, bearing);
                    string arrow = Mathf.Abs(rel) < 18f ? "\u25B2"
                        : rel > 0f ? "\u25B6" : "\u25C0";
                    label += "   " + arrow + " LAWAN " +
                        Mathf.RoundToInt(to.magnitude) + "m";
                }
                else if (nearest != null && Playing)
                {
                    Vector3 to = nearest.transform.position -
                        PlayerCamera.transform.position;
                    float bearing = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                    float rel = Mathf.DeltaAngle(yawDeg, bearing);
                    string arrow = Mathf.Abs(rel) < 18f ? "\u25B2"
                        : rel > 0f ? "\u25B6" : "\u25C0";
                    label += "   " + arrow + " " +
                        (nearest.type == MonsterType.Boss ? "BOSS " : "") +
                        Mathf.RoundToInt(bestDist) + "m";
                }
                compassText.text = label;
            }
            if (crosshairRing != null && PlayerCamera != null)
            {
                bool aiming = false;
                if (Playing && IsVersus && opponentAvatar != null)
                {
                    Ray ray = PlayerCamera.ViewportPointToRay(
                        new Vector3(0.5f, 0.5f, 0f));
                    Vector3 center = opponentAvatar.transform.position +
                        Vector3.up * 0.35f;
                    aiming = Vector3.Angle(ray.direction,
                        center - ray.origin) < 5f;
                }
                else if (Playing && !IsVersus)
                {
                    Ray ray = PlayerCamera.ViewportPointToRay(
                        new Vector3(0.5f, 0.5f, 0f));
                    foreach (var m in monsters.Values)
                    {
                        Vector3 center = m.transform.position +
                            Vector3.up * (m.height * 0.55f);
                        if (Vector3.Angle(ray.direction,
                                center - ray.origin) < 5f)
                        { aiming = true; break; }
                    }
                }
                var target = aiming
                    ? new Color(1f, 0.3f, 0.25f, 0.95f)
                    : new Color(1f, 1f, 1f, 0.85f);
                crosshairRing.color = Color.Lerp(crosshairRing.color,
                    target, 12f * Time.deltaTime);
                var rt = crosshairRing.GetComponent<RectTransform>();
                float size = Mathf.Lerp(rt.sizeDelta.x,
                    aiming ? 62f : 84f, 12f * Time.deltaTime);
                rt.sizeDelta = new Vector2(size, size);
                if (crosshairText != null)
                    crosshairText.color = crosshairRing.color;
            }
        }

        void Update()
        {
            UpdateLook();
            UpdateWebcamQuad();
            UpdateCompassAndCrosshair();
            if (hitmarkerTimer > 0f)
            {
                hitmarkerTimer -= Time.deltaTime;
                if (hitmarkerText != null)
                {
                    var c = hitmarkerText.color;
                    c.a = Mathf.Clamp01(hitmarkerTimer / 0.18f);
                    hitmarkerText.color = c;
                }
            }
            if (killFeedTimer > 0f)
            {
                killFeedTimer -= Time.deltaTime;
                if (killFeedTimer <= 0f && killFeedText != null)
                    killFeedText.text = "";
            }
            if (statusTimer > 0f)
            {
                statusTimer -= Time.deltaTime;
                if (statusTimer <= 0f && messageText != null) messageText.text = "";
            }
            if (opponentFlashTimer > 0f)
            {
                opponentFlashTimer -= Time.deltaTime;
                if (opponentFlashTimer <= 0f) RestoreOpponentColors();
            }
            if (hurtDirTimer > 0f && damageDirText != null)
            {
                hurtDirTimer -= Time.deltaTime;
                var rt = damageDirText.GetComponent<RectTransform>();
                float rad = hurtDirAngle * Mathf.Deg2Rad;
                rt.anchoredPosition = new Vector2(
                    Mathf.Sin(rad) * 150f, Mathf.Cos(rad) * 150f);
                rt.localRotation =
                    Quaternion.Euler(0f, 0f, -hurtDirAngle);
                var dc = damageDirText.color;
                dc.a = Mathf.Clamp01(hurtDirTimer / 0.9f);
                damageDirText.color = dc;
            }
            if (monsterDirTimer > 0f && monsterDirText != null)
            {
                monsterDirTimer -= Time.deltaTime;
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
                    // Flyer/boss di atas: panah didorong ke atas layar.
                    if (to.y > 1.2f && Mathf.Abs(monsterDirAngle) < 60f)
                        monsterDirAngle *= 0.35f;
                }
                var mrt = monsterDirText.GetComponent<RectTransform>();
                float mrad = monsterDirAngle * Mathf.Deg2Rad;
                mrt.anchoredPosition = new Vector2(
                    Mathf.Sin(mrad) * 118f, Mathf.Cos(mrad) * 118f);
                mrt.localRotation =
                    Quaternion.Euler(0f, 0f, -monsterDirAngle);
                var mc = monsterDirText.color;
                mc.a = Mathf.Clamp01(monsterDirTimer / 1.5f);
                monsterDirText.color = mc;
                if (monsterDirTimer <= 0f) lastAttacker = null;
            }
            if (damageFlash != null)
            {
                var c = damageFlash.color;
                c.a = Mathf.Max(0f, c.a - Time.deltaTime * 1.4f);
                // Sekarat: tepi layar berdenyut merah.
                if (Playing && playerHp > 0f && playerHp <= 28f && !downed)
                    c.a = Mathf.Max(c.a,
                        0.22f + 0.16f * Mathf.Sin(Time.time * 6f));
                damageFlash.color = c;
                if (hpNumberText != null && c.a <= 0.05f)
                    hpNumberText.color = Color.white;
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

            // Spawning wave (single + host co-op)
            if (!IsVersus && Mode != GameMode.CoopClient)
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
                else if (monsters.Count == 0)
                {
                    intermissionTimer += Time.deltaTime;
                    if (intermissionTimer > 3f)
                    {
                        intermissionTimer = 0f;
                        playerHp = Mathf.Min(100f, playerHp + 15f);
                        NextWave();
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
                            N0(m.hp) + "|" + N0(m.maxHp) + "\n");
                    }
                    net.Send(sb.ToString());
                }
                if (IsCoop)
                    net.Send("PHP|" + N0(playerHp) + "|" + (downed ? "1" : "0"));
                if (IsVersus)
                    net.Send("POS|" + N(CurrentYawDelta) + "|" +
                        N0(playerHp) + "|" + VersusRound);
            }
            if (IsVersus) UpdateOpponentAvatar();
        }
    }
}
