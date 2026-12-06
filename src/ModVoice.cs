// Mod Idol Voice 2.0: lets portrait mods ship their own idol voice lines.
// Put wav files at <Mods>/<ModName>/Voice/<body_id>/<ID>.wav, e.g. Voice/8801/001_Joy1.wav
// Extra takes of one line: 001_Joy1~old.wav (a take is picked at random).
//
// No method patching (Harmony detours do not fire for this game on Apple Silicon / Rosetta).
// Instead:
//  1. the mod's params.json sets "vo_default": "Idol<body_id>", so the game asks Addressables for
//     "VO/Idol/Idol<body_id>/Idol<body_id>_<ID>.wav" like for its own voiced idols;
//  2. a resource locator + provider registered with Addressables (once, when it initialises) answer
//     those addresses with the wav files. Nothing runs per frame.
// (The Mana storyline needs no plugin: the mod overrides the date "define the relationship" dialogues.)
using System; using System.Collections; using System.Collections.Generic; using System.IO; using System.Reflection;
using BepInEx; using UnityEngine;
using UnityEngine.AddressableAssets; using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.ResourceLocations; using UnityEngine.ResourceManagement.ResourceProviders;

[BepInPlugin("inori.modvoice", "Mod Idol Voice", "2.3.0")]
public class ModVoice : BaseUnityPlugin
{
    static ModVoice I; static BepInEx.Logging.ManualLogSource Log;
    // body_id -> voice ID -> takes
    static readonly Dictionary<string, Dictionary<string, List<AudioClip>>> Banks = new Dictionary<string, Dictionary<string, List<AudioClip>>>();
    static readonly System.Random Rnd = new System.Random();
    const string Prefix = "VO/Idol/Idol";
    static VoiceProvider provider; static VoiceLocator locator;
    void Awake()
    {
        I = this; Log = Logger;
        LoadAll();
        // testing aid: with BepInEx/modvoice_bg.txt present the game keeps running while its window is in the background
        if (File.Exists(Path.Combine(Paths.BepInExRootPath, "modvoice_bg.txt"))) { Application.runInBackground = true; Diag("runInBackground on (test mode)"); }
        // no per-frame work (the game stops/destroys plugin objects); register once Addressables is ready
        try { Addressables.InitializeAsync().Completed += h => { try { Register(); } catch (Exception e) { Diag("register error " + e); } }; }
        catch (Exception e) { Diag("init hook error " + e); }
        // our locator gets dropped later (e.g. when a save loads): put it back on every scene load / focus change
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += (sc, m) => SafeRegister("scene " + sc.name);
        Application.focusChanged += f => SafeRegister("focus");
        // the game prints "Couldn't find the clip: <id>" when a {"parameter":"sound"} name is not in its list:
        // if it is one of the mods' Audio/Sounds files, play it ourselves (fallback when the injected list was replaced)
        Application.logMessageReceived += OnLog;
    }

    const string MissingClip = "Couldn't find the clip: ";
    static AudioSource player;
    static void OnLog(string msg, string stack, LogType type)
    {
        try
        {
            if (msg != null && msg.StartsWith(NoAsset)) { OnNoAsset(msg.Substring(NoAsset.Length).Trim()); return; }
            if (msg == null || !msg.StartsWith(MissingClip) || Application.platform == RuntimePlatform.WindowsPlayer) return;
            AudioClip clip;
            if (!Sounds.TryGetValue(msg.Substring(MissingClip.Length).Trim(), out clip)) return;
            if (player == null)
            {
                var go = new GameObject("ModVoiceAudio"); DontDestroyOnLoad(go); go.hideFlags = HideFlags.HideAndDontSave;
                player = go.AddComponent<AudioSource>(); player.playOnAwake = false; player.spatialBlend = 0f;
            }
            player.volume = SoundVolume();
            player.PlayOneShot(clip);
            Diag("story sound played: " + clip.name + " (volume " + player.volume.ToString("0.00") + ")");
        }
        catch (Exception e) { Diag("story sound error " + e.Message); }
    }
    // VO.Play prints "NO ASSET <address>" when no locator knows the address. The game drops our locator when a save
    // loads, so for our idols this is the normal path: play the line ourselves, then put the locator back.
    const string NoAsset = "NO ASSET ";
    static AudioSource voPlayer;
    static void OnNoAsset(string address)
    {
        string body, id;
        if (!Parse(address, out body, out id)) return;
        var clip = Resolve(address);
        if (clip != null)
        {
            if (voPlayer == null)
            {
                var go = new GameObject("ModVoiceVO"); DontDestroyOnLoad(go); go.hideFlags = HideFlags.HideAndDontSave;
                voPlayer = go.AddComponent<AudioSource>(); voPlayer.playOnAwake = false; voPlayer.spatialBlend = 0f;
            }
            float vol = 1f;
            try
            {
                var src = VOSource();
                if (src != null) { vol = src.volume; voPlayer.outputAudioMixerGroup = src.outputAudioMixerGroup; }
            }
            catch { }
            voPlayer.Stop(); voPlayer.clip = clip; voPlayer.volume = vol; voPlayer.Play();
            Diag("played via fallback: " + address + " (volume " + vol.ToString("0.00") + ")");
        }
        SafeRegister("no asset");
    }
    static AudioSource VOSource()
    {
        if (tVO == null)
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                if (asm.GetName().Name == "Assembly-CSharp") { tVO = asm.GetType("VO"); tGirlsData = asm.GetType("data_girls"); }
        if (tVO == null) return null;
        var f = tVO.GetField("audio_source", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        return f == null ? null : f.GetValue(null) as AudioSource;
    }
    static float SoundVolume()
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm.GetName().Name != "Assembly-CSharp") continue;
                var t = asm.GetType("MusicManager"); if (t == null) break;
                var m = t.GetMethod("GetSoundVolume", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (m != null && m.GetParameters().Length == 0) return Convert.ToSingle(m.Invoke(null, null));
            }
        }
        catch { }
        return 1f;
    }
    static void SafeRegister(string why)
    {
        try { if (registeredOnce) Register(why); } catch (Exception e) { Diag("re-register error " + e.Message); }
        try { InjectSounds(why); } catch (Exception e) { Diag("inject error " + e.Message); }
        try { FixGirls(why); } catch (Exception e) { Diag("fixgirls error " + e.Message); }
    }

    // ---------- make sure every idol using a mod body with a voice bank asks for that bank ----------
    static Type tGirlsData, tVO;
    static bool selfPlayed;
    static void FixGirls(string why)
    {
        if (Banks.Count == 0) return;
        if (tGirlsData == null)
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                if (asm.GetName().Name == "Assembly-CSharp") { tGirlsData = asm.GetType("data_girls"); tVO = asm.GetType("VO"); }
        if (tGirlsData == null) return;
        var fl = tGirlsData.GetField("girl", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        var girls = fl == null ? null : fl.GetValue(null) as IList;
        if (girls == null || girls.Count == 0) return;
        bool test = File.Exists(Path.Combine(Paths.BepInExRootPath, "modvoice_bg.txt"));
        var getName = tVO == null ? null : tVO.GetMethod("GetIdolName", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { girls[0].GetType() }, null);
        int fixedN = 0; object testGirl = null;
        foreach (var g in girls)
        {
            if (g == null) continue;
            var gt = g.GetType();
            var tas = gt.GetField("textureAssets").GetValue(g) as IList;
            string body = null;
            if (tas != null)
                foreach (var ta in tas)
                {
                    if (ta == null) continue;
                    if (Convert.ToInt32(ta.GetType().GetField("type").GetValue(ta)) != 0) continue;
                    var asset = ta.GetType().GetField("asset").GetValue(ta);
                    if (asset == null) continue;
                    var at = asset.GetType();
                    body = Convert.ToString(at.GetField("body_id").GetValue(asset));
                    if (Banks.ContainsKey(body))
                    {
                        var want = "Idol" + body; var f = at.GetField("DefaultVO");
                        if ((f.GetValue(asset) as string) != want) { f.SetValue(asset, want); fixedN++; }
                        if (testGirl == null) testGirl = g;
                    }
                }
            if (test)
            {
                string vo = "?"; try { if (getName != null) vo = getName.Invoke(null, new[] { g }) as string; } catch { }
                Diag("girl " + gt.GetField("firstName").GetValue(g) + " " + gt.GetField("lastName").GetValue(g) + " body=" + body + " vo=" + vo);
            }
        }
        if (fixedN > 0 || test) Diag("fixgirls (" + why + "): set DefaultVO on " + fixedN + " assets, " + girls.Count + " girls");
        if (test && testGirl != null && !selfPlayed && tVO != null)
        {
            selfPlayed = true;
            var play = tVO.GetMethod("Play", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(string), testGirl.GetType() }, null);
            Diag("selftest VO.Play(043_Greeting1) on " + testGirl.GetType().GetField("firstName").GetValue(testGirl) + " method=" + (play != null));
            if (play != null) play.Invoke(null, new object[] { "043_Greeting1", testGirl });
        }
    }

    // ---------- story sounds ----------
    // A mod's {"target":"audio","parameter":"custom_sound"} loads Audio/Sounds/<name>.wav with UnityWebRequest from a bare
    // path; on macOS Unity turns "/Users/..." into "http://localhost/Users/..." and it fails (Windows paths work).
    // The built-in {"parameter":"sound"} effect instead looks the name up in audioAssets.sound (a list of id + clip),
    // so on non-Windows we add every mod's Audio/Sounds/*.wav to that list. Events carry both effects:
    // Windows plays custom_sound (no plugin needed), macOS plays sound (with this plugin).
    static readonly Dictionary<string, AudioClip> Sounds = new Dictionary<string, AudioClip>();
    static void LoadSounds(List<string> roots)
    {
        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            foreach (var mod in Directory.GetDirectories(root))
            {
                var sdir = Path.Combine(Path.Combine(mod, "Audio"), "Sounds");
                if (!Directory.Exists(sdir)) continue;
                foreach (var wav in Directory.GetFiles(sdir, "*.wav"))
                {
                    var id = Path.GetFileNameWithoutExtension(wav);
                    if (Sounds.ContainsKey(id)) continue;
                    try { Sounds[id] = ReadWav(wav); } catch (Exception e) { Diag("sound skip " + wav + ": " + e.Message); }
                }
            }
        }
        Diag("story sounds loaded: " + Sounds.Count);
    }
    static Type audioAssetsType;
    static void InjectSounds(string why)
    {
        if (Sounds.Count == 0 || Application.platform == RuntimePlatform.WindowsPlayer) return;
        if (audioAssetsType == null)
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm.GetName().Name != "Assembly-CSharp") continue;
                audioAssetsType = asm.GetType("audioAssets");
            }
        if (audioAssetsType == null) { Diag("audioAssets type not found"); return; }
        var field = audioAssetsType.GetField("sound", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (field == null) { Diag("audioAssets.sound not found"); return; }
        var itemType = field.FieldType.IsArray ? field.FieldType.GetElementType() : field.FieldType.GetGenericArguments()[0];
        var fId = itemType.GetField("id"); var fClip = itemType.GetField("clip");
        int added = 0, objs = 0;
        foreach (var o in Resources.FindObjectsOfTypeAll(audioAssetsType))
        {
            objs++;
            var list = field.GetValue(o) as IList;
            if (list == null || list.IsFixedSize) continue;
            var have = new HashSet<string>();
            foreach (var it in list) if (it != null) have.Add(fId.GetValue(it) as string);
            foreach (var kv in Sounds)
            {
                if (have.Contains(kv.Key)) continue;
                var item = Activator.CreateInstance(itemType);
                fId.SetValue(item, kv.Key); fClip.SetValue(item, kv.Value);
                list.Add(item); added++;
            }
        }
        if (added > 0) Diag("sounds injected (" + why + "): " + added + " into " + objs + " audioAssets");
    }
    static bool registeredOnce;


    // ---------- loading ----------
    void LoadAll()
    {
        var roots = new List<string> { Path.Combine(Application.persistentDataPath, "Mods") };
        var ws = Path.GetFullPath(Path.Combine(Paths.GameRootPath, "../../workshop/content/821880"));
        if (Directory.Exists(ws)) roots.Add(ws);
        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            foreach (var mod in Directory.GetDirectories(root))
            {
                var vdir = Path.Combine(mod, "Voice");
                if (!Directory.Exists(vdir)) continue;
                foreach (var bodyDir in Directory.GetDirectories(vdir))
                {
                    var key = Path.GetFileName(bodyDir);
                    if (!Banks.ContainsKey(key)) Banks[key] = new Dictionary<string, List<AudioClip>>();
                    int n = 0;
                    foreach (var wav in Directory.GetFiles(bodyDir, "*.wav"))
                    {
                        try
                        {
                            var clip = ReadWav(wav);
                            var vid = clip.name; var t = vid.IndexOf('~'); if (t > 0) vid = vid.Substring(0, t);
                            List<AudioClip> takes;
                            if (!Banks[key].TryGetValue(vid, out takes)) Banks[key][vid] = takes = new List<AudioClip>();
                            takes.Add(clip); n++;
                        }
                        catch (Exception e) { Diag("load fail " + wav + ": " + e.Message); }
                    }
                    Diag(Path.GetFileName(mod) + ": body " + key + " -> " + Banks[key].Count + " lines, " + n + " files");
                }
            }
        }
        LoadSounds(roots);
    }

    static AudioClip ReadWav(string path)
    {
        var b = File.ReadAllBytes(path);
        if (b.Length < 44 || b[0] != 'R' || b[8] != 'W') throw new Exception("not a wav");
        int pos = 12, ch = 1, rate = 24000, bits = 16, dataOff = -1, dataLen = 0;
        while (pos + 8 <= b.Length)
        {
            string id = System.Text.Encoding.ASCII.GetString(b, pos, 4); int len = BitConverter.ToInt32(b, pos + 4);
            if (id == "fmt ") { ch = BitConverter.ToInt16(b, pos + 10); rate = BitConverter.ToInt32(b, pos + 12); bits = BitConverter.ToInt16(b, pos + 22); }
            else if (id == "data") { dataOff = pos + 8; dataLen = Math.Min(len, b.Length - dataOff); break; }
            pos += 8 + len + (len & 1);
        }
        if (dataOff < 0 || bits != 16) throw new Exception("unsupported wav (bits=" + bits + ")");
        int n = dataLen / 2; var data = new float[n];
        for (int i = 0; i < n; i++) data[i] = BitConverter.ToInt16(b, dataOff + i * 2) / 32768f;
        var clip = AudioClip.Create(Path.GetFileNameWithoutExtension(path), n / ch, ch, rate, false);
        clip.SetData(data, 0);
        clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return clip;
    }

    // ---------- Addressables ----------
    static void Register() { Register("init"); }
    static void Register(string why)
    {
        if (Banks.Count == 0) return;
        foreach (var l in Addressables.ResourceLocators) if (l is VoiceLocator) return;
        if (provider == null) provider = new VoiceProvider();
        if (!Addressables.ResourceManager.ResourceProviders.Contains(provider)) Addressables.ResourceManager.ResourceProviders.Add(provider);
        if (locator == null) locator = new VoiceLocator();
        Addressables.AddResourceLocator(locator, null, null);
        Diag("voice locator registered (" + why + ")");
        if (registeredOnce) return; registeredOnce = true;
        // self-test (test mode only): load two addresses exactly the way VO.Play does
        if (File.Exists(Path.Combine(Paths.BepInExRootPath, "modvoice_bg.txt")))
            foreach (var addr in new[] { "VO/Idol/Idol8801/Idol8801_041_Calling4.wav", "VO/Idol/Idol8800/Idol8800_043_Greeting1.wav", "VO/Idol/Idol8801/Idol8801_999_Nothing1.wav" })
            {
                var exists = false; IList<IResourceLocation> locs;
                foreach (var l in Addressables.ResourceLocators) if (l.Locate(addr, null, out locs)) { exists = true; break; }
                var a2 = addr;
                Addressables.LoadAssetAsync<AudioClip>(a2).Completed += h => Diag("selftest " + a2 + " exists=" + exists + " -> " + h.Status + " " + (h.Result != null ? h.Result.name + " " + h.Result.length.ToString("0.00") + "s" : "null"));
            }
    }

    // "VO/Idol/Idol8801/Idol8801_001_Joy1.wav" -> body "8801", id "001_Joy1"
    internal static bool Parse(string address, out string body, out string id)
    {
        body = id = null;
        if (address == null || !address.StartsWith(Prefix)) return false;
        int slash = address.IndexOf('/', Prefix.Length); if (slash < 0) return false;
        body = address.Substring(Prefix.Length, slash - Prefix.Length);
        if (!Banks.ContainsKey(body)) return false;
        var file = address.Substring(slash + 1);
        int us = file.IndexOf('_'); if (us < 0) return false;
        id = file.Substring(us + 1);
        if (id.EndsWith(".wav")) id = id.Substring(0, id.Length - 4);
        return true;
    }

    static string Category(string id)
    {
        var s = id.Contains("_") ? id.Substring(id.IndexOf('_') + 1) : id;
        return s.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
    }

    internal static AudioClip Resolve(string address)
    {
        string body, id;
        if (!Parse(address, out body, out id)) return null;
        var bank = Banks[body];
        List<AudioClip> pool;
        string how = "exact";
        if (!bank.TryGetValue(id, out pool) || pool.Count == 0)
        {
            var cat = Category(id); var same = new List<AudioClip>(); var all = new List<AudioClip>();
            foreach (var kv in bank) { all.AddRange(kv.Value); if (Category(kv.Key) == cat) same.AddRange(kv.Value); }
            pool = same.Count > 0 ? same : all; how = same.Count > 0 ? "same mood" : "any";
        }
        if (pool.Count == 0) return null;
        var clip = pool[Rnd.Next(pool.Count)];
        Diag("play " + body + " " + id + " -> " + clip.name + " (" + how + ")");
        return clip;
    }

    class VoiceLocator : IResourceLocator
    {
        int locates;
        public string LocatorId { get { return "ModIdolVoice"; } }
        public IEnumerable<object> Keys { get { return new object[0]; } }
        public bool Locate(object key, Type type, out IList<IResourceLocation> locations)
        {
            locations = null;
            var s = key as string; string body, id;
            if (!Parse(s, out body, out id)) return false;
            if (++locates <= 20) Diag("locate " + s);
            locations = new List<IResourceLocation> { new ResourceLocationBase(s, s, typeof(VoiceProvider).FullName, typeof(AudioClip)) };
            return true;
        }
    }

    class VoiceProvider : ResourceProviderBase
    {
        public override void Provide(ProvideHandle h)
        {
            var clip = Resolve(h.Location.InternalId);
            h.Complete(clip, clip != null, clip == null ? new Exception("no mod voice for " + h.Location.InternalId) : null);
        }
        public override void Release(IResourceLocation location, object asset) { }   // our clips stay loaded
    }

    // ---------- debug log: BepInEx/modvoice_debug.txt ----------
    static StreamWriter diagFile;
    internal static void Diag(string msg)
    {
        try
        {
            if (diagFile == null) diagFile = new StreamWriter(Path.Combine(Paths.BepInExRootPath, "modvoice_debug.txt"), false) { AutoFlush = true };
            diagFile.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg);
        }
        catch { }
        if (Log != null) Log.LogInfo(msg);
    }
}
