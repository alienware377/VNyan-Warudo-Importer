using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace WarudoImporter
{
    /// <summary>
    /// VNyan plugin entry point: imports a .warudo (uMod) character mod as if it were a
    /// .vsfavatar.
    ///
    /// Pipeline: unpack the container -> load the AssetBundle inside it -> rebuild the humanoid
    /// rig and synthesise the VRM components VNyan expects -> seed VNyan's own avatar cache and
    /// let VNyan load it. Because the last step is VNyan's normal .vsfavatar path, everything
    /// downstream (face tracking, expressions, hand gestures, chains, colliders, node graph) works
    /// exactly as it does for a native avatar.
    ///
    /// Physics: components stripped by uMod are rebuilt from the bundle's link data (Magica
    /// Cloth 2 and VRM spring bones run natively, VRChat PhysBones are converted to
    /// DynamicBone). A physbones.json export for the PhysBones plugin is also available.
    /// </summary>
    public partial class WarudoImporterPlugin : MonoBehaviour, VNyanInterface.IButtonClickedHandler
    {
        const string BUTTON_NAME = "Warudo Importer";
        const string SETTINGS_ID = "WarudoImporter";
        const string LOG = "[WarudoImporter] ";
        // Released version of this build and the GitHub repo the update check reads.
        const string VERSION = "v1.5.0";
        const string REPO = "alienware377/VNyan-Warudo-Importer";

        // Assigned by the AssetBundle build (WarudoImporterBuild.cs).
        public GameObject windowPrefab;

        // ----- state -----
        string selectedPath;
        WarudoContainer container;
        WarudoBundle.Result loaded;
        GameObject template;              // what VNyan instantiates from
        bool templateHandedOff;           // true once VNyan's cache owns it (never destroy it then)
        Transform stagingHolder;          // inactive, persistent parent that hides templates pre-import
        AvatarPrep.Result prep;
        ModRestore.Result restore;
        string unityProjectPath;
        string lastDir;                   // folder the file picker opens in next time
        List<RecentFiles.Entry> recent = new List<RecentFiles.Entry>();
        VsfAvatarExport.Job exportJob;
        Texture2D coverTex;
        readonly Dictionary<HumanBodyBones, string> boneOverrides = new Dictionary<HumanBodyBones, string>();
        List<GenChain> detectedChains = new List<GenChain>();
        readonly GenOptions genOptions = new GenOptions();
        AvatarPrep.Options prepOptions = new AvatarPrep.Options();

        // Physics target: convert the mod's bone physics into VNyan's native DynamicBone during
        // import (Warudo's approach, self-contained), or leave it to the physbones.json path.
        bool convertDynBone = true;

        // ----- UI -----
        GameObject window;
        Text fileLabel, modInfoLabel, statusLabel;
        RawImage coverImage;
        RectTransform boneContent, chainContent;
        Font uiFont;
        readonly StringBuilder log = new StringBuilder();
        readonly Dictionary<string, Slider> sliders = new Dictionary<string, Slider>();
        readonly Dictionary<string, InputField> valueFields = new Dictionary<string, InputField>();

        // Fold-out sections, scroll cap and "?" chips (SetupChrome).
        const string SECTIONS_FILE = "warudoimporter.sections.txt";
        const string CHROME_LOG = "[WarudoImporter] ";
        PluginChrome.TitleTree sections;
        PluginChrome.HelpChips mainHelp;
        readonly List<PluginChrome.HelpChips> sideHelp = new List<PluginChrome.HelpChips>();
        Text backupHint;
        string backupHintDefault = "";
        float backupHintResetAt;
        bool chromeWarned;

        // Recent files pop-up (over the window, never taller than the screen, its list scrolls).
        GameObject recentPanel;
        RectTransform recentRt;
        RectTransform recentList;
        Button recentClearBtn;
        const float RECENT_W = 536f;
        const float RECENT_ROW = 40f;

        // Picker overlay (bone assignment).
        GameObject pickerWindow;
        RectTransform pickerContent;
        Text pickerTitle;
        HumanBodyBones pickerBone;
        const float PICKER_H = 430f;

        static readonly string[] CATEGORY_TOGGLES = { "Hair", "Skirt", "Tail", "Ears", "Breast", "Misc" };

        // ------------------------------------------------------------------ lifecycle

        void Awake()
        {
            try { VNyanInterface.VNyanInterface.VNyanUI.registerPluginButton(BUTTON_NAME, this); }
            catch (Exception e) { Debug.LogWarning(LOG + "registerPluginButton failed: " + e.Message); }

            uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            // Parking a template under an INACTIVE PARENT hides it (activeInHierarchy false, so no
            // Awake/Update/rendering) while leaving the template's own activeSelf flag untouched.
            // That distinction matters: see the comment in VNyanBridge.Load.
            GameObject holder = new GameObject("WarudoImporterStaging");
            holder.SetActive(false);
            DontDestroyOnLoad(holder);
            stagingHolder = holder.transform;

            // Must happen before any avatar bundle is loaded: components whose assembly is not
            // yet in the domain deserialize as dead scripts and lose the creator's tuning for
            // good. Doing it here, at startup, covers every later import.
            DynamicBoneConvert.PreloadPhysicsAssemblies();

            // A backup chosen with Restore is put back before the settings are first read.
            PluginChrome.ApplyPendingRestore("WarudoImporter", BackupPaths());
            LoadSettings();
            SetupWindow();
            // "Update vX" button left of the X when GitHub has a newer release. Nothing else sits
            // on the right of the header (the title is left-aligned), so no extra inset is needed.
            if (window != null)
                PluginChrome.CheckForUpdate(this, window.GetComponent<RectTransform>(), REPO, VERSION, LOG, uiFont, 0f);
            Log("Ready. VNyan loader hook: " + (VNyanBridge.Available ? "available" : "NOT AVAILABLE"));
            Log("Physics assemblies present: " + DynamicBoneConvert.DescribePhysicsAssemblies());
            Log("uMod relink: " + (UModRelink.Available
                ? "available: " + UModRelink.Describe()
                : "unavailable (" + (UModRelink.LastError ?? "?") + ")"));
            if (!VNyanBridge.Available) Log(VNyanBridge.Diagnose());
        }

        public void pluginButtonClicked()
        {
            if (window == null) { Log("Window prefab missing from the .vnobj."); return; }
            bool show = !window.activeSelf;
            window.SetActive(show);
            if (show) window.transform.SetAsLastSibling();
        }

        void Update()
        {
            // Our cache key is not a real file, so VNyan's avatar cache has to stay enabled or the
            // next avatar reload fails. It gets reset whenever VNyan reloads its app settings.
            VNyanBridge.HoldCacheOpen();

            // The short message next to Back up / Restore goes back to its normal text after a while.
            if (backupHint != null && backupHintResetAt > 0f && Time.unscaledTime >= backupHintResetAt)
            {
                backupHintResetAt = 0f;
                backupHint.text = backupHintDefault;
            }
        }

        void OnDestroy()
        {
            if (coverTex != null) Destroy(coverTex);
        }

        // ------------------------------------------------------------------ actions

        void OnBrowse()
        {
            // Open where the last file came from, then next to the current file, then the home folder.
            string start = RecentFiles.ExistingDir(lastDir);
            if (start == null && !string.IsNullOrEmpty(selectedPath))
            {
                try { start = RecentFiles.ExistingDir(Path.GetDirectoryName(selectedPath)); }
                catch { }
            }
            if (start == null) start = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            string pick = null;
            try { pick = NativeFileDialog.OpenFile("Choose a Warudo model", start, "Warudo mods (*.warudo)", "*.warudo"); }
            catch (Exception e) { Log("File dialog failed: " + e.Message); }

            if (string.IsNullOrEmpty(pick))
            {
                // VNyan's own dialog as a fallback (some hosts block comdlg32).
                try { pick = VNyanInterface.VNyanInterface.VNyanUI.openLoadFileDialog(start, new string[] { "warudo" }); }
                catch { }
            }
            if (string.IsNullOrEmpty(pick)) return;

            LoadFromPath(pick);
        }

        /// <summary>
        /// The one way a file gets loaded, whether it came from the file picker or from the
        /// recent files list: remember it, then unpack and analyze it.
        /// </summary>
        void LoadFromPath(string path)
        {
            selectedPath = path;
            if (fileLabel != null) fileLabel.text = Path.GetFileName(path);
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) lastDir = dir;
            }
            catch { }
            try
            {
                RecentFiles.Add(recent, path);
                Debug.Log(LOG + "Recent files: added " + Path.GetFileName(path) + " (" + recent.Count + " in the list).");
            }
            catch (Exception e) { Debug.LogWarning(LOG + "recent list: " + e.Message); }
            SaveSettings();
            Analyze();
        }

        /// <summary>Unpack + load + prepare, without handing anything to VNyan yet.</summary>
        void Analyze()
        {
            log.Length = 0;
            ShowLog();
            ReleasePrevious();

            if (string.IsNullOrEmpty(selectedPath) || !File.Exists(selectedPath))
            {
                Log("Pick a .warudo file first."); Flush(); return;
            }

            try
            {
                // NOT "WarudoImporter": VNyanSettings.saveSettings(SETTINGS_ID, ...) writes a
                // FILE with exactly that name into persistentDataPath, and the directory create
                // then fails with "a file or directory with the same name already exists".
                string cacheRoot = Path.Combine(Application.persistentDataPath, "WarudoImporterCache");
                container = WarudoContainer.Open(selectedPath, cacheRoot);
            }
            catch (Exception e) { Log("Could not open the container: " + e.Message); Flush(); return; }

            Log("Mod: " + container.DisplayName + "  v" + container.modVersion);
            if (!string.IsNullOrEmpty(container.author)) Log("Author: " + container.author);
            if (!string.IsNullOrEmpty(container.unityVersion)) Log("Built with Unity " + container.unityVersion +
                                                                  " (running on " + Application.unityVersion + ")");
            ShowCover();

            loaded = WarudoBundle.Load(container.bundlePath);
            if (!loaded.Ok) { Log("AssetBundle: " + loaded.error); Flush(); return; }
            Log("Loaded asset: " + loaded.assetName);
            Log(WarudoBundle.DescribeAssets(loaded.bundle));

            // Instantiate straight into the inactive staging parent. Creating it at the scene
            // root first would activate it for one frame, and every script on the mod would
            // run its Awake before we have had a chance to fix anything up.
            template = Instantiate(loaded.prefab, stagingHolder, false);
            template.name = container.DisplayName;
            // Hidden via the parent, not via SetActive(false) on the object itself. See the
            // comment in VNyanBridge.Load for why that distinction matters.
            template.SetActive(true);
            templateHandedOff = false;
            // The bundle container can go now; the assets it produced stay alive because the
            // instantiated copy references them.
            WarudoBundle.Release(loaded);

            // Rebuild the mod's real components from uMod's link data before anything inspects
            // the avatar. Everything downstream (physics conversion, native Magica Cloth, VRM
            // spring bones) depends on those components existing, and they do not until this
            // runs. No-ops when the uMod runtime is not on this machine.
            restore = ModRestore.Restore(template, container.bundlePath);
            for (int i = 0; i < restore.notes.Count; i++) Log(restore.notes[i]);

            // Fall back to driving uMod's own relinker, for the rare bundle this cannot read.
            if (restore.rebuilt == 0)
            {
                List<string> relinkNotes = new List<string>();
                int revived = UModRelink.Relink(template, relinkNotes);
                for (int i = 0; i < relinkNotes.Count; i++) Log(relinkNotes[i]);
                if (revived > 0)
                    Log("uMod relink: rebuilt " + revived + " original component(s) with the creator's " +
                        "authored values (" + UModRelink.Source + ").");
            }

            Log(WarudoBundle.Describe(template));
            Log(WarudoBundle.DescribeComponents(template));

            prepOptions.title = container.DisplayName;
            prepOptions.author = container.author;
            prepOptions.version = container.modVersion;
            prepOptions.thumbnail = coverTex;
            prepOptions.boneOverrides = boneOverrides;
            prepOptions.modBlendShapeAvatar = loaded.blendShapeAvatar;
            if (loaded.blendShapeAvatar != null)
                Log("Mod ships its own expression set: " +
                    VrmReflect.ClipCount(loaded.blendShapeAvatar) + " authored clips.");

            prep = AvatarPrep.Prepare(template, prepOptions);
            Log(prep.Summary());

            Animator anim = template.GetComponent<Animator>();

            // Collider radii are metres, so a chibi or a giant needs them rescaled. Measure once
            // per model and push it into the slider so the user starts from a sane value.
            float measured = PhysBonesGen.MeasureScale(anim);
            if (Mathf.Abs(measured - genOptions.scale) > 0.05f)
            {
                genOptions.scale = measured;
                Slider s;
                if (sliders.TryGetValue("PhysScale", out s) && s != null) s.value = measured;
                Log("Physics scale set to " + measured.ToString("0.##", CultureInfo.InvariantCulture) +
                    " from the model's leg length.");
            }

            detectedChains = PhysBonesGen.Detect(template, anim, genOptions);
            Log("Physics candidates found: " + detectedChains.Count);

            RebuildBoneList();
            RebuildChainList();
            Flush();
        }

        void OnImport()
        {
            ShowLog();
            if (template == null) { Log("Analyze a .warudo file first."); Flush(); return; }
            if (prep == null || !prep.Ok)
            {
                Log("Not importable yet. Fix the errors above first.");
                Flush();
                return;
            }

            // Convert the mod's bone physics to live DynamicBone components BEFORE handing the
            // avatar over, so they self-simulate the moment VNyan instantiates it, the same way
            // Warudo converts VRC PhysBones to Dynamic Bones at load.
            if (convertDynBone)
            {
                if (DynamicBoneConvert.DynamicBoneAvailable)
                {
                    Animator anim = template.GetComponent<Animator>();
                    DynamicBoneConvert.Options dopt = new DynamicBoneConvert.Options();
                    dopt.gen = genOptions;
                    if (restore != null)
                    {
                        // The mod's own Magica Cloth and spring bones are alive now, so those
                        // chains are already simulated, and converting them as well would fight.
                        dopt.preClaimed = restore.nativelyDriven;
                        if (restore.HasNativeCloth) dopt.fromMagicaCloth = false;
                        if (restore.HasNativeSpringBones) dopt.fromSpringBone = false;
                    }
                    DynamicBoneConvert.Result dres = DynamicBoneConvert.Convert(template, anim, dopt);
                    for (int i = 0; i < dres.notes.Count; i++) Log(dres.notes[i]);
                    Log("DynamicBone: " + dres.Total + " chain(s), " + dres.colliders + " collider(s).");
                }
                else Log("DynamicBone type not found in this VNyan build, physics not converted.");
            }

            string key = VNyanBridge.CacheKeyFor(selectedPath);
            if (VNyanBridge.Load(key, template))
            {
                templateHandedOff = true;
                Log("Handed to VNyan as \"" + Path.GetFileName(key) + "\".");
                Log("VNyan's avatar cache is now held open for this session. It has to be, because " +
                    "that key is not a real file on disk.");
                StartCoroutine(ReportPhysicsWhenReady());
            }
            else Log("Import failed: " + VNyanBridge.LastError);
            Flush();
        }

        /// <summary>
        /// Magica Cloth builds its simulation over the first frames after the avatar appears,
        /// so whether physics is actually running can only be reported a moment later.
        /// </summary>
        System.Collections.IEnumerator ReportPhysicsWhenReady()
        {
            yield return new WaitForSeconds(3f);

            GameObject avatar = null;
            try { avatar = VNyanInterface.VNyanInterface.VNyanAvatar.getAvatarObject() as GameObject; }
            catch (Exception e) { Log("Could not read back the avatar: " + e.Message); }

            if (avatar == null) { Log("Avatar not reachable yet, physics status unknown."); Flush(); yield break; }
            Log(ModRestore.DescribePhysicsState(avatar));
            Flush();
        }

        /// <summary>
        /// Adds the "Export .vsfavatar" button by cloning one of the existing ones and
        /// re-spacing the row, so the button matches the panel's styling without the .vnobj
        /// having to be rebuilt.
        /// </summary>
        void AddVsfAvatarButton()
        {
            if (Find<Button>("Button_ExportVsf") != null) return;
            Button phys = Find<Button>("Button_ExportPhys");
            if (phys == null) return;

            GameObject clone = Instantiate(phys.gameObject, phys.transform.parent);
            clone.name = "Button_ExportVsf";
            clone.transform.SetSiblingIndex(phys.transform.GetSiblingIndex() + 1);

            Text label = clone.GetComponentInChildren<Text>();
            if (label != null) label.text = "Export .vsfavatar";

            Button b = clone.GetComponent<Button>();
            if (b != null)
            {
                b.onClick.RemoveAllListeners();
                b.onClick.AddListener(OnExportVsfAvatar);
            }

            LayoutButtonRow(new string[] { "Button_Analyze", "Button_Import", "Button_ExportPhys", "Button_ExportVsf" });
        }

        /// <summary>Spreads the named buttons evenly across the span they already occupy.</summary>
        void LayoutButtonRow(string[] names)
        {
            var rects = new List<RectTransform>();
            for (int i = 0; i < names.Length; i++)
            {
                Button b = Find<Button>(names[i]);
                if (b == null) return;
                rects.Add(b.GetComponent<RectTransform>());
            }

            float left = float.MaxValue, right = float.MinValue;
            for (int i = 0; i < rects.Count; i++)
            {
                RectTransform rt = rects[i];
                float l = rt.anchoredPosition.x - rt.pivot.x * rt.sizeDelta.x;
                if (l < left) left = l;
                if (l + rt.sizeDelta.x > right) right = l + rt.sizeDelta.x;
            }

            const float gap = 6f;
            float width = (right - left - gap * (rects.Count - 1)) / rects.Count;
            if (width < 40f) return;   // too cramped to be worth rearranging

            for (int i = 0; i < rects.Count; i++)
            {
                RectTransform rt = rects[i];
                float l = left + i * (width + gap);
                rt.sizeDelta = new Vector2(width, rt.sizeDelta.y);
                rt.anchoredPosition = new Vector2(l + rt.pivot.x * width, rt.anchoredPosition.y);

                // Four labels in the space of three: let the text shrink rather than clip.
                Text t = rt.GetComponentInChildren<Text>();
                if (t != null)
                {
                    t.resizeTextForBestFit = true;
                    t.resizeTextMinSize = 9;
                    t.resizeTextMaxSize = t.fontSize;
                    t.horizontalOverflow = HorizontalWrapMode.Wrap;
                }
            }
        }

        /// <summary>
        /// Builds a real .vsfavatar. VNyan is a Unity player and players cannot build
        /// AssetBundles, so this hands the job to a Unity editor running headlessly.
        /// </summary>
        void OnExportVsfAvatar()
        {
            ShowLog();
            if (exportJob != null && !exportJob.Done)
            { Log("An export is already running. Give it a moment."); Flush(); return; }

            if (string.IsNullOrEmpty(selectedPath) || !File.Exists(selectedPath))
            { Log("Choose a .warudo file first."); Flush(); return; }

            if (!VsfAvatarExport.ToolsetAvailable)
            {
                Log("The offline converter sources are not installed next to the plugin. Select " +
                    "the repo's UnityToolset\\Assets\\WarudoConvert folder.");
                Flush();
                string tp = NativeFileDialog.PickFolder("Locate UnityToolset\\Assets\\WarudoConvert",
                                                        VsfAvatarExport.PluginDir);
                if (string.IsNullOrEmpty(tp) || !VsfAvatarExport.LooksLikeToolset(tp))
                { Log("That folder does not contain the converter (Editor\\WarudoBatchConvert.cs)."); Flush(); return; }
                VsfAvatarExport.ConfiguredToolsetDir = tp;
                SaveSettings();
            }

            if (!VsfAvatarExport.IsUnityProject(unityProjectPath))
            {
                Log("Pick the Unity project to build in. It needs UniVRM and the shaders this mod " +
                    "uses already installed. The Warudo SDK project is the natural choice.");
                Flush();
                string picked = NativeFileDialog.PickFolder("Unity project to build the .vsfavatar in", unityProjectPath);
                if (string.IsNullOrEmpty(picked)) { Log("Cancelled."); Flush(); return; }
                if (!VsfAvatarExport.IsUnityProject(picked))
                { Log("That folder has no Assets\\ and ProjectSettings\\, so it is not a Unity project."); Flush(); return; }
                unityProjectPath = picked;
                SaveSettings();
            }

            string outDir = NativeFileDialog.PickFolder("Where to save the .vsfavatar",
                                                        Path.GetDirectoryName(selectedPath));
            if (string.IsNullOrEmpty(outDir)) { Log("Cancelled."); Flush(); return; }

            var opt = new VsfAvatarExport.Options();
            opt.warudoPath = selectedPath;
            opt.projectPath = unityProjectPath;
            opt.outputDir = outDir;
            opt.modUnityVersion = container != null ? container.unityVersion : null;
            opt.stripAnimators = prepOptions.stripNestedAnimators;
            opt.disableConstraints = prepOptions.disableConstraints;
            opt.writePhysBonesJson = !convertDynBone;
            opt.materialRecipe = MaterialStudioRecipe(VNyanBridge.CacheKeyFor(selectedPath));

            var notes = new List<string>();
            exportJob = VsfAvatarExport.Start(opt, notes);
            for (int i = 0; i < notes.Count; i++) Log(notes[i]);
            Flush();

            if (exportJob != null) StartCoroutine(WatchExport(exportJob));
        }

        /// <summary>
        /// Saved material edits for this model from Material Studio, when that separate plugin is
        /// installed (found by name, never referenced). "" or null when there are none.
        /// </summary>
        string MaterialStudioRecipe(string cacheKey)
        {
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = asm.GetType("MaterialStudio.MaterialStudioPlugin", false);
                    if (t == null) continue;
                    MethodInfo mi = t.GetMethod("RecipePathFor", BindingFlags.Public | BindingFlags.Static);
                    string p = mi != null ? mi.Invoke(null, new object[] { cacheKey }) as string : null;
                    if (!string.IsNullOrEmpty(p)) Log("Material Studio edits for this model: " + Path.GetFileName(p));
                    return p;
                }
            }
            catch (Exception e) { Log("Material Studio lookup failed: " + e.Message); }
            return null;
        }

        System.Collections.IEnumerator WatchExport(VsfAvatarExport.Job job)
        {
            int ticks = 0;
            while (!job.Done)
            {
                yield return new WaitForSeconds(5f);
                if (++ticks % 6 == 0)
                {
                    Log("...still building (" + (int)job.Elapsed.TotalSeconds + "s)");
                    Flush();
                }
            }

            string produced = job.ProducedFile();
            if (job.ExitCode == 0 && !string.IsNullOrEmpty(produced) && File.Exists(produced))
            {
                Log("Wrote " + produced + " (" + (new FileInfo(produced).Length / (1024 * 1024)) + " MB). " +
                    "Load it with VNyan's normal Load Avatar button, no plugin needed.");
            }
            else
            {
                Log("The .vsfavatar build failed (Unity exit code " + job.ExitCode + "). Last of its log:");
                Log(job.Tail(25));
                Log("Full log: " + job.logPath);
            }
            Flush();
        }

        void OnExportPhysBones()
        {
            ShowLog();
            if (template == null) { Log("Analyze a .warudo file first."); Flush(); return; }

            Animator anim = template.GetComponent<Animator>();
            List<GenChain> enabled = new List<GenChain>();
            for (int i = 0; i < detectedChains.Count; i++)
                if (detectedChains[i].enabled) enabled.Add(detectedChains[i]);

            if (convertDynBone)
                Log("NOTE: 'Convert to DynamicBone' is ON, so this avatar already has live physics. " +
                    "Running the PhysBones plugin on physbones.json too would double-drive the same " +
                    "bones (jitter). Turn DynamicBone off, or don't load this JSON in PhysBones.");

            string json = PhysBonesGen.BuildJson(template, anim, enabled, genOptions);
            string target = Path.Combine(Application.persistentDataPath, "physbones.json");
            string err;
            string written = PhysBonesGen.Write(json, target, out err);
            if (written == null) Log("Could not write physbones.json: " + err);
            else
            {
                Log("Wrote " + enabled.Count + " chains to " + written);
                Log("Open the PhysBones plugin and press Reload to pick it up.");
            }
            Flush();
        }

        void ReleasePrevious()
        {
            // A handed-off template is now VNyan's cache entry: AvatarCache.GetAvatarCache will
            // return it again on every future reload of this avatar, so it must never be
            // destroyed. An analyzed-but-never-imported template is only ours, so drop it here
            // rather than leaking one every time the user re-analyzes.
            if (template != null && !templateHandedOff) Destroy(template);
            template = null;

            if (loaded != null) WarudoBundle.Release(loaded);
            loaded = null;
            container = null;
            prep = null;
            restore = null;
            if (coverTex != null) { Destroy(coverTex); coverTex = null; }
            if (coverImage != null) coverImage.texture = null;
        }

        // ------------------------------------------------------------------ UI construction

        void SetupWindow()
        {
            if (windowPrefab == null) { Debug.LogWarning(LOG + "no window prefab in the bundle."); return; }
            try { window = (GameObject)VNyanInterface.VNyanInterface.VNyanUI.instantiateUIPrefab(windowPrefab); }
            catch (Exception e) { Debug.LogWarning(LOG + "instantiateUIPrefab failed: " + e.Message); return; }
            if (window == null) return;

            BuildWindow();
            window.SetActive(false);
        }

        // Everything that happens once the window exists. Apart from SetupWindow so that an offline
        // picture test can hand in a window made from the prefab.
        void BuildWindow()
        {
            RectTransform wrt = window.GetComponent<RectTransform>();
            if (wrt != null) wrt.anchoredPosition = Vector2.zero;

            DropPrefabChips();
            fileLabel = Find<Text>("Label_File");
            modInfoLabel = Find<Text>("Label_ModInfo");
            statusLabel = Find<Text>("Label_Status");
            coverImage = Find<RawImage>("Image_Cover");
            boneContent = FindRect("BoneContent");
            chainContent = FindRect("ChainContent");
            pickerWindow = FindGO("Panel_Picker");
            pickerContent = FindRect("PickerContent");
            pickerTitle = Find<Text>("Label_PickerTitle");
            if (pickerWindow != null) pickerWindow.SetActive(false);

            WireButton("Button_Browse", OnBrowse);
            WireButton("Button_Analyze", Analyze);
            WireButton("Button_Import", OnImport);
            WireButton("Button_ExportPhys", OnExportPhysBones);
            WireButton("Button_Close", OnClose);
            WireButton("Button_PickerClose", ClosePicker);
            WireButton("Button_ChainsAll", delegate { SetAllChains(true); });
            WireButton("Button_ChainsNone", delegate { SetAllChains(false); });
            AddVsfAvatarButton();
            AddCloseButtons();
            AddRecentButton();
            PrepareBottomRow();
            PluginChrome.AddBackupButtons(window, "WarudoImporter", BackupPaths(), SaveSettings, SayBackup);
            WidenBackupButtons(wrt);

            BindToggle("Toggle_StripAnimators", prepOptions.stripNestedAnimators,
                       delegate (bool v) { prepOptions.stripNestedAnimators = v; SaveSettings(); });
            BindToggle("Toggle_DisableConstraints", prepOptions.disableConstraints,
                       delegate (bool v) { prepOptions.disableConstraints = v; SaveSettings(); });
            BindToggle("Toggle_GenColliders", genOptions.generateColliders,
                       delegate (bool v) { genOptions.generateColliders = v; SaveSettings(); });
            BindToggle("Toggle_ConvertDynBone", convertDynBone,
                       delegate (bool v) { convertDynBone = v; SaveSettings(); });

            for (int i = 0; i < CATEGORY_TOGGLES.Length; i++)
            {
                string cat = CATEGORY_TOGGLES[i];
                BindToggle("Toggle_" + cat, CategoryEnabled(cat),
                           delegate (bool v) { SetCategory(cat, v); SaveSettings(); });
            }

            BindSlider("PhysScale", genOptions.scale, 0.25f, 4f,
                       delegate (float v) { genOptions.scale = v; SaveSettings(); });

            // Last: the height cap with its scroll bar, the fold-out sections and the "?" chips.
            try { TightenToggles(); SetupChrome(); }
            catch (Exception e)
            {
                if (!chromeWarned) { chromeWarned = true; Debug.LogWarning(LOG + "window sections failed: " + e); }
            }
        }

        // The window's own "?" chips (Help_*) are baked into the prefab. The shared chips replace them,
        // and a cloned button must not carry a dead one.
        void DropPrefabChips()
        {
            List<GameObject> old = new List<GameObject>();
            Transform[] all = window.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
                if (all[i] != null && all[i].name.StartsWith("Help_")) old.Add(all[i].gameObject);
            for (int i = 0; i < old.Count; i++) KillGo(old[i]);
        }

        // Each tick box is cut to its words, so its "?" chip sits right behind them and not at the far end of a wide row.
        void TightenToggles()
        {
            Toggle[] all = window.GetComponentsInChildren<Toggle>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Toggle t = all[i];
                if (t == null || t.GetComponentInParent<ScrollRect>(true) != null) continue;
                Text label = null;
                Text[] texts = t.GetComponentsInChildren<Text>(true);
                for (int k = 0; k < texts.Length && label == null; k++) if (texts[k].name == "Label") label = texts[k];
                if (label == null) continue;
                RectTransform rt = (RectTransform)t.transform;
                float want = 23f + label.preferredWidth + 22f;
                if (want < rt.sizeDelta.x) rt.sizeDelta = new Vector2(want, rt.sizeDelta.y);
            }
        }

        /// <summary>The plugin's settings file. The extracted model cache next to it is not backed up.</summary>
        static string[] BackupPaths()
        {
            return new string[] { Path.Combine(Application.persistentDataPath, SETTINGS_ID) };
        }

        // ----- height cap, sections, chips -----

        const float HEADER_H = 36f;       // title bar: never scrolls
        const float LOG_H = 150f;         // the status log, in its own section
        const float BOTTOM_ROW_H = 20f;   // the row with the hint text and Back up / Restore

        void SetupChrome()
        {
            RectTransform wrt = window.GetComponent<RectTransform>();
            if (wrt == null) return;
            PrepareBonePicker();

            PluginChrome.CapOptions o = new PluginChrome.CapOptions();
            o.HeaderHeight = HEADER_H;
            o.Pinned = new string[] { "Title" };
            o.Keep = new string[] { "Panel_Picker" };
            PluginChrome.CapWindow(wrt, o);

            sections = new PluginChrome.TitleTree(wrt, CHROME_LOG, SECTIONS_FILE, uiFont);
            sections.Add("start", "Start here", "Button_Browse", true)
                .Add("options", "Options", "Toggle_StripAnimators", false)
                .Add("chains", "Sway chains", "Toggle_Hair", false)
                .Add("bones", "Humanoid bones", "BoneScrollView", false)
                .Add("log", "Log", "StatusScrollView", false)
                .Add("backup", "Back up and restore", "Label_BackupHint", false)
                .Hide("Hdr_Options", "Hdr_Chains", "Hdr_Bones");
            sections.Build();

            Dictionary<string, string> tips = BuildTips();
            mainHelp = PluginChrome.HelpChips.Attach(wrt, CHROME_LOG, uiFont, tips);
            mainHelp.AddAll();
            mainHelp.Report();

            // The pop-up lists come last so the main window's count does not include them.
            sideHelp.Clear();
            BuildRecentPanel();
            if (recentRt != null)
            {
                PluginChrome.HelpChips rh = PluginChrome.HelpChips.Attach(recentRt, CHROME_LOG, uiFont, tips);
                rh.AddAll();
                Transform rtitle = PluginChrome.FindDeep(recentRt, "Recent_Title");
                if (rtitle != null) HeadingChip(rh, (RectTransform)rtitle, "Recent_Title");
                sideHelp.Add(rh);
            }
            RectTransform prt = pickerWindow != null ? pickerWindow.GetComponent<RectTransform>() : null;
            if (prt != null)
            {
                PluginChrome.HelpChips ph = PluginChrome.HelpChips.Attach(prt, CHROME_LOG, uiFont, tips);
                ph.AddAll();
                if (pickerTitle != null) ph.Add(pickerTitle.rectTransform, "Label_PickerTitle");
                sideHelp.Add(ph);
            }
            List<PluginChrome.HelpChips> all = new List<PluginChrome.HelpChips>(sideHelp);
            all.Add(mainHelp);
            PluginChrome.LogUnusedTips(CHROME_LOG, tips, all, new string[0]);
        }

        // A "?" behind the words of a heading: the heading box is cut to its text so the chip sits right after it.
        static void HeadingChip(PluginChrome.HelpChips help, RectTransform rt, string key)
        {
            Text tx = rt.GetComponent<Text>();
            if (tx != null)
            {
                float w = tx.preferredWidth + 22f;
                if (w < rt.sizeDelta.x) rt.sizeDelta = new Vector2(w, rt.sizeDelta.y);
            }
            RectTransform chip = help.Add(rt, key);
            if (chip != null) chip.anchoredPosition = new Vector2(-2f, -(rt.sizeDelta.y - 13f) * 0.5f);
        }

        /// <summary>Opens the "Log" section (it is closed until something is written).</summary>
        void ShowLog()
        {
            try { if (sections != null) sections.SetOpen("log", true); }
            catch (Exception e) { Debug.LogWarning(LOG + "log section: " + e.Message); }
        }

        // The last row of the window: a short line of text on the left, Back up and Restore on the right.
        // The log gets a useful height. The window grows by what is added; its top stays where it was.
        void PrepareBottomRow()
        {
            RectTransform wrt = window.GetComponent<RectTransform>();
            RectTransform status = FindRect("StatusScrollView");
            if (wrt == null || status == null) return;
            float oldH = wrt.rect.height;
            float top = -status.anchoredPosition.y;
            status.sizeDelta = new Vector2(status.sizeDelta.x, LOG_H);
            float rowTop = top + LOG_H + 10f;
            float newH = rowTop + BOTTOM_ROW_H + 6f;
            wrt.sizeDelta = new Vector2(wrt.sizeDelta.x, newH);
            wrt.anchoredPosition = new Vector2(wrt.anchoredPosition.x, wrt.anchoredPosition.y - (newH - oldH) * 0.5f);

            backupHintDefault = "A copy of this plugin's settings.";
            backupHint = MakeLabel(wrt, "Label_BackupHint", backupHintDefault, 12f, rowTop, wrt.rect.width - 12f - 172f - 8f, BOTTOM_ROW_H);
            backupHint.fontSize = 11;
            backupHint.color = new Color(0.62f, 0.65f, 0.72f);
            backupHint.horizontalOverflow = HorizontalWrapMode.Wrap;
            backupHint.verticalOverflow = VerticalWrapMode.Truncate;
            backupHint.resizeTextForBestFit = true;
            backupHint.resizeTextMinSize = 8;
            backupHint.resizeTextMaxSize = 11;
        }

        // The shared Back up and Restore buttons are 58 px wide, too narrow once the "?" chip sits on them.
        // They get 76 px each (they are bottom right anchored children of the window at this point).
        void WidenBackupButtons(RectTransform wrt)
        {
            try
            {
                RectTransform bk = PluginChrome.FindDeep(wrt, "Btn_Backup") as RectTransform;
                RectTransform rs = PluginChrome.FindDeep(wrt, "Btn_Restore") as RectTransform;
                if (bk == null || rs == null || bk.parent != rs.parent) return;
                const float bw = 76f, gap = 4f;
                float rsRight = rs.anchoredPosition.x + (1f - rs.pivot.x) * rs.sizeDelta.x;
                float rsLeft = rsRight - bw;
                float bkRight = rsLeft - gap;
                SetSpan(rs, rsLeft, rsRight);
                SetSpan(bk, bkRight - bw, bkRight);
            }
            catch (Exception e) { Debug.LogWarning(LOG + "back up buttons: " + e.Message); }
        }

        static void SetSpan(RectTransform r, float left, float right)
        {
            r.sizeDelta = new Vector2(right - left, r.sizeDelta.y);
            r.anchoredPosition = new Vector2(left + r.pivot.x * (right - left), r.anchoredPosition.y);
        }

        // "Saved a backup (6:48 PM)" and the like appear in the hint line of the last section for a few seconds.
        void SayBackup(string text)
        {
            Debug.Log(LOG + text);
            if (backupHint == null) return;
            backupHint.text = text;
            backupHintResetAt = Time.unscaledTime + 8f;
        }

        void OnClose()
        {
            CloseRecent();
            if (window != null) window.SetActive(false);
        }

        /// <summary>
        /// The shared top-right X (PluginChrome) on the main window and on the bone picker, in
        /// place of the prefab's own X and the picker's "Close" (those are hidden, still wired).
        /// Both X spots were free apart from the buttons they replace, so nothing else moves.
        /// </summary>
        void AddCloseButtons()
        {
            RectTransform wrt = window.GetComponent<RectTransform>();
            PluginChrome.EnsureCloseX(wrt, OnClose, uiFont);
            PluginChrome.HideOtherClose(wrt, "Button_Close");

            RectTransform prt = pickerWindow != null ? pickerWindow.GetComponent<RectTransform>() : null;
            if (prt != null)
            {
                PluginChrome.EnsureCloseX(prt, ClosePicker, uiFont);
                PluginChrome.HideOtherClose(prt, "Button_PickerClose");
            }
        }

        // ----- pop-ups: never taller than the screen -----

        /// <summary>
        /// Puts a pop-up (a child of the window) below the window's title bar, centred, at most
        /// <paramref name="full"/> tall and always inside the canvas with a small margin. Run it each time the pop-up opens.
        /// </summary>
        void PlacePopup(RectTransform panel, float full, float width)
        {
            RectTransform wrt = window.GetComponent<RectTransform>();
            RectTransform cv = wrt.parent as RectTransform;
            float top = wrt.rect.yMax - 38f;
            float lowest = -100000f, highest = 100000f;
            if (cv != null && cv.rect.height > 50f)
            {
                Vector3[] c = new Vector3[4];
                cv.GetWorldCorners(c);
                Vector3 lo = wrt.InverseTransformPoint(c[0]);
                Vector3 hi = wrt.InverseTransformPoint(c[2]);
                lowest = lo.y + 12f;
                highest = hi.y - 12f;
            }
            if (top > highest) top = highest;
            float h = Mathf.Min(full, top - lowest);
            h = Mathf.Max(h, Mathf.Min(160f, highest - lowest));
            if (top - h < lowest) top = lowest + h;
            panel.sizeDelta = new Vector2(width, h);
            panel.anchoredPosition = new Vector2((wrt.rect.width - width) * 0.5f, top - wrt.rect.yMax);
        }

        // The bone picker (made in the prefab) stretches with its height so its list can scroll.
        void PrepareBonePicker()
        {
            if (pickerWindow == null) return;
            RectTransform sv = FindRect("PickerScrollView");
            if (sv != null) PluginChrome.Stretch(sv, 10f, 36f, 10f, 10f);
            pickerWindow.AddComponent<SwallowScroll>();
        }

        /// <summary>Keeps the mouse wheel over a pop-up from also scrolling the window behind it.</summary>
        sealed class SwallowScroll : MonoBehaviour, UnityEngine.EventSystems.IScrollHandler
        {
            public void OnScroll(UnityEngine.EventSystems.PointerEventData e) { e.Use(); }
        }

        // ----- recent files -----

        /// <summary>A "Recent files" button at the right end of the file row.</summary>
        void AddRecentButton()
        {
            try
            {
                Button browse = Find<Button>("Button_Browse");
                if (browse == null || fileLabel == null || window == null) return;
                RectTransform brt = browse.GetComponent<RectTransform>();
                RectTransform lrt = fileLabel.rectTransform;

                const float bw = 92f;
                float right = lrt.anchoredPosition.x + lrt.sizeDelta.x;
                lrt.sizeDelta = new Vector2(lrt.sizeDelta.x - bw - 6f, lrt.sizeDelta.y);
                fileLabel.horizontalOverflow = HorizontalWrapMode.Wrap;
                fileLabel.verticalOverflow = VerticalWrapMode.Truncate;

                Button open = MakeButton(browse.transform.parent, "Button_Recent", "Recent files",
                                         right - bw, -brt.anchoredPosition.y, bw, brt.sizeDelta.y);
                open.onClick.AddListener(ToggleRecent);
            }
            catch (Exception e) { Debug.LogWarning(LOG + "recent files button: " + e.Message); }
        }

        /// <summary>
        /// The pop-up the button opens. Built after the window's own sections so it is a plain child of
        /// the window: it is placed, and cut to the screen height, every time it opens.
        /// </summary>
        void BuildRecentPanel()
        {
            try
            {
                if (window == null || recentPanel != null) return;
                RectTransform wrt = window.GetComponent<RectTransform>();
                const float pw = RECENT_W;
                recentPanel = new GameObject("Panel_Recent", typeof(RectTransform));
                recentRt = recentPanel.GetComponent<RectTransform>();
                recentRt.SetParent(wrt, false);
                recentRt.anchorMin = new Vector2(0f, 1f); recentRt.anchorMax = new Vector2(0f, 1f); recentRt.pivot = new Vector2(0f, 1f);
                recentRt.sizeDelta = new Vector2(pw, 300f);
                Image bg = recentPanel.AddComponent<Image>();
                bg.color = new Color(0.10f, 0.11f, 0.14f, 0.99f);
                recentPanel.AddComponent<SwallowScroll>();

                Text title = MakeLabel(recentRt, "Recent_Title", "Recent files", 10f, 6f, pw - 100f, 24f);
                title.fontSize = 13; title.fontStyle = FontStyle.Bold;
                Button close = MakeButton(recentRt, "Recent_Close", "Close", pw - 82f, 8f, 72f, 22f);
                close.onClick.AddListener(CloseRecent);

                // The list: stretches with the panel and scrolls (slim bar on the right).
                RectTransform content;
                RectTransform sv = MakeScrollView(recentRt, "RecentScrollView", out content, pw - 20f - 12f);
                PluginChrome.Stretch(sv, 10f, 36f, 10f, 46f);
                recentList = content;

                recentClearBtn = MakeButton(recentRt, "Recent_Clear", "Clear list", 10f, 0f, 90f, 24f);
                RectTransform crt = (RectTransform)recentClearBtn.transform;
                crt.anchorMin = new Vector2(0f, 0f); crt.anchorMax = new Vector2(0f, 0f); crt.pivot = new Vector2(0f, 0f);
                crt.anchoredPosition = new Vector2(10f, 10f);
                recentClearBtn.onClick.AddListener(ClearRecent);
                Text hint = MakeLabel(recentRt, "Hint", "Loads the file just like Browse does. The x only removes it from this list.",
                                      110f, 0f, pw - 120f, 28f);
                RectTransform hrt = hint.rectTransform;
                hrt.anchorMin = new Vector2(0f, 0f); hrt.anchorMax = new Vector2(0f, 0f); hrt.pivot = new Vector2(0f, 0f);
                hrt.anchoredPosition = new Vector2(110f, 8f);
                hint.fontSize = 10;
                hint.color = new Color(0.62f, 0.65f, 0.72f);

                recentPanel.SetActive(false);
            }
            catch (Exception e) { Debug.LogWarning(LOG + "recent files UI: " + e.Message); }
        }

        /// <summary>
        /// A scroll view made in code: a masked viewport, a content rectangle (top-left, fixed width) and a slim
        /// bar on the right. Rows go into <paramref name="content"/>.
        /// </summary>
        RectTransform MakeScrollView(Transform parent, string name, out RectTransform content, float contentWidth)
        {
            const float barW = 8f;
            GameObject sv = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(ScrollRect));
            RectTransform svr = (RectTransform)sv.transform;
            svr.SetParent(parent, false);
            svr.anchorMin = new Vector2(0f, 1f); svr.anchorMax = new Vector2(0f, 1f); svr.pivot = new Vector2(0f, 1f);
            svr.sizeDelta = new Vector2(contentWidth + 4f + barW, 100f);
            sv.GetComponent<Image>().color = new Color(0.08f, 0.08f, 0.10f, 0.92f);

            GameObject vp = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            RectTransform vprt = (RectTransform)vp.transform;
            vprt.SetParent(svr, false);
            vprt.anchorMin = Vector2.zero; vprt.anchorMax = Vector2.one; vprt.pivot = new Vector2(0f, 1f);
            vprt.offsetMin = new Vector2(2f, 2f);
            vprt.offsetMax = new Vector2(-2f - barW, -2f);
            vp.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.001f);

            GameObject cgo = new GameObject(name + "Content", typeof(RectTransform));
            content = (RectTransform)cgo.transform;
            content.SetParent(vprt, false);
            content.anchorMin = new Vector2(0f, 1f); content.anchorMax = new Vector2(0f, 1f); content.pivot = new Vector2(0f, 1f);
            content.sizeDelta = new Vector2(contentWidth, 40f);
            content.anchoredPosition = Vector2.zero;

            GameObject bgo = new GameObject("Bar", typeof(RectTransform), typeof(Image), typeof(Scrollbar));
            RectTransform brt = (RectTransform)bgo.transform;
            brt.SetParent(svr, false);
            brt.anchorMin = new Vector2(1f, 0f); brt.anchorMax = new Vector2(1f, 1f); brt.pivot = new Vector2(1f, 0.5f);
            brt.sizeDelta = new Vector2(barW, -4f);
            brt.anchoredPosition = new Vector2(-2f, 0f);
            bgo.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.10f);
            GameObject hgo = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            RectTransform hrt = (RectTransform)hgo.transform;
            hrt.SetParent(brt, false);
            hrt.anchorMin = Vector2.zero; hrt.anchorMax = Vector2.one;
            hrt.offsetMin = Vector2.zero; hrt.offsetMax = Vector2.zero;
            Image himg = hgo.GetComponent<Image>();
            himg.color = new Color(0.78f, 0.82f, 0.9f, 0.55f);
            Scrollbar sb = bgo.GetComponent<Scrollbar>();
            sb.handleRect = hrt;
            sb.targetGraphic = himg;
            sb.direction = Scrollbar.Direction.BottomToTop;

            ScrollRect sr = sv.GetComponent<ScrollRect>();
            sr.viewport = vprt;
            sr.content = content;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 18f;
            sr.verticalScrollbar = sb;
            sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            return svr;
        }

        void ToggleRecent()
        {
            if (recentPanel == null) return;
            if (recentPanel.activeSelf) { CloseRecent(); return; }
            RebuildRecent();
            float full = 36f + Mathf.Max(1, recent.Count) * RECENT_ROW + 12f + 46f;
            PlacePopup(recentRt, full, RECENT_W);
            recentPanel.SetActive(true);
            recentPanel.transform.SetAsLastSibling();
        }

        void CloseRecent()
        {
            if (recentPanel != null) recentPanel.SetActive(false);
        }

        void ClearRecent()
        {
            recent.Clear();
            SaveSettings();
            RebuildRecent();
            if (recentRt != null) PlacePopup(recentRt, 36f + RECENT_ROW + 12f + 46f, RECENT_W);
            Debug.Log(LOG + "Recent files: list cleared.");
        }

        void RebuildRecent()
        {
            if (recentList == null) return;
            try
            {
                ClearChildren(recentList);
                if (recentClearBtn != null) recentClearBtn.interactable = recent.Count > 0;
                if (recent.Count == 0)
                {
                    MakeLabel(recentList, "Empty", "Nothing here yet. Files you load will show up here.",
                              4f, 6f, recentList.sizeDelta.x - 8f, 22f);
                    SetContentHeight(recentList, RECENT_ROW);
                    return;
                }

                float w = recentList.sizeDelta.x;
                Color good = new Color(0.88f, 0.9f, 0.95f);
                Color dim = new Color(0.52f, 0.54f, 0.58f);
                for (int i = 0; i < recent.Count; i++)
                {
                    string path = recent[i].path;
                    bool exists = false;
                    try { exists = File.Exists(path); } catch { }
                    float y = i * RECENT_ROW;

                    if (i % 2 == 0)
                    {
                        GameObject stripe = new GameObject("Stripe", typeof(RectTransform));
                        RectTransform srt = stripe.GetComponent<RectTransform>();
                        srt.SetParent(recentList, false);
                        srt.anchorMin = new Vector2(0f, 1f); srt.anchorMax = new Vector2(0f, 1f); srt.pivot = new Vector2(0f, 1f);
                        srt.anchoredPosition = new Vector2(0f, -y);
                        srt.sizeDelta = new Vector2(w, RECENT_ROW);
                        Image si = stripe.AddComponent<Image>();
                        si.color = new Color(1f, 1f, 1f, 0.04f);
                        si.raycastTarget = false;
                    }

                    string name; string folder;
                    try { name = Path.GetFileName(path); folder = Path.GetDirectoryName(path); }
                    catch { name = path; folder = ""; }

                    Button load = MakeButton(recentList, "Load_" + i, "Load", 4f, y + 6f, 56f, 28f);
                    load.interactable = exists;
                    string captured = path;
                    load.onClick.AddListener(delegate { LoadRecent(captured); });

                    Text nameLbl = MakeLabel(recentList, "Name", name, 68f, y + 3f, w - 68f - 32f, 18f);
                    nameLbl.fontStyle = FontStyle.Bold;
                    nameLbl.horizontalOverflow = HorizontalWrapMode.Overflow;
                    nameLbl.color = exists ? good : dim;

                    string when = RecentFiles.DateText(recent[i].loaded);
                    string sub = exists
                        ? RecentFiles.Shorten(folder, 52) + "   |   " + when
                        : "file moved or deleted   |   was " + RecentFiles.Shorten(folder, 34);
                    Text subLbl = MakeLabel(recentList, "Sub", sub, 68f, y + 21f, w - 68f - 32f, 16f);
                    subLbl.fontSize = 10;
                    subLbl.horizontalOverflow = HorizontalWrapMode.Overflow;
                    subLbl.color = exists ? new Color(0.66f, 0.7f, 0.78f) : dim;

                    Button rm = MakeButton(recentList, "Remove_" + i, "x", w - 26f, y + 8f, 22f, 22f);
                    rm.onClick.AddListener(delegate { RemoveRecent(captured); });
                }
                SetContentHeight(recentList, recent.Count * RECENT_ROW);
            }
            catch (Exception e) { Debug.LogWarning(LOG + "recent list: " + e.Message); }
        }

        void LoadRecent(string path)
        {
            bool exists = false;
            try { exists = File.Exists(path); } catch { }
            if (!exists) { RebuildRecent(); return; }   // it vanished since the list was drawn
            CloseRecent();
            Debug.Log(LOG + "Recent files: loading " + Path.GetFileName(path) + " from the list.");
            LoadFromPath(path);
        }

        void RemoveRecent(string path)
        {
            RecentFiles.Remove(recent, path);
            SaveSettings();
            RebuildRecent();
            if (recentRt != null && recentPanel != null && recentPanel.activeSelf)
                PlacePopup(recentRt, 36f + Mathf.Max(1, recent.Count) * RECENT_ROW + 12f + 46f, RECENT_W);
        }

        // ----- bone mapping list -----

        /// <summary>
        /// Only the 15 bones Unity actually requires get a row. Listing all 55 turns the panel
        /// into a wall, and fingers are optional anyway.
        /// </summary>
        void RebuildBoneList()
        {
            if (boneContent == null) return;
            ClearChildren(boneContent);
            if (prep == null || prep.boneMap == null)
            {
                AddRowLabel(boneContent, 0, prep != null && prep.animator != null && prep.animator.avatar != null &&
                                            prep.animator.avatar.isHuman
                    ? "Model already has a humanoid rig, nothing to map."
                    : "Analyze a model to see its bone mapping.");
                return;
            }

            HumanBodyBones[] req = HumanoidMapper.Required;
            float y = 0f;
            for (int i = 0; i < req.Length; i++)
            {
                HumanBodyBones b = req[i];
                Transform t;
                bool ok = prep.boneMap.map.TryGetValue(b, out t) && t != null;
                string label = b.ToString() + ":  " + (ok ? t.name : "<not found>");
                AddPickRow(boneContent, y, label, ok, b);
                y += 24f;
            }
            SetContentHeight(boneContent, y);
        }

        void AddPickRow(RectTransform parent, float y, string label, bool ok, HumanBodyBones bone)
        {
            GameObject row = new GameObject("BoneRow_" + bone, typeof(RectTransform));
            RectTransform rt = row.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(4f, -y);
            rt.sizeDelta = new Vector2(parent.rect.width - 12f, 22f);

            Text txt = MakeLabel(rt, "Label", label, 0f, 0f, rt.sizeDelta.x - 62f, 22f);
            txt.color = ok ? new Color(0.88f, 0.9f, 0.95f) : new Color(1f, 0.55f, 0.5f);

            Button btn = MakeButton(rt, "Pick", "Pick", rt.sizeDelta.x - 58f, 0f, 56f, 20f);
            HumanBodyBones captured = bone;
            btn.onClick.AddListener(delegate { OpenPicker(captured); });
        }

        void OpenPicker(HumanBodyBones bone)
        {
            if (pickerWindow == null || pickerContent == null || template == null) return;
            pickerBone = bone;
            if (pickerTitle != null)
            {
                pickerTitle.text = "Assign " + bone;
                // The "?" sits right behind the words, so the title box is cut to its text.
                RectTransform trt = pickerTitle.rectTransform;
                trt.sizeDelta = new Vector2(Mathf.Min(224f, pickerTitle.preferredWidth + 22f), trt.sizeDelta.y);
            }
            pickerWindow.SetActive(true);
            pickerWindow.transform.SetAsLastSibling();
            PlacePopup((RectTransform)pickerWindow.transform, PICKER_H, 320f);

            ClearChildren(pickerContent);
            Transform[] all = template.GetComponentsInChildren<Transform>(true);
            float y = 0f;
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                // Skinned-mesh nodes are never bones; hiding them keeps the list navigable.
                if (t.GetComponent<Renderer>() != null) continue;
                Button b = MakeButton(pickerContent, "Pick_" + i, t.name, 4f, y, pickerContent.rect.width - 16f, 20f);
                string name = t.name;
                b.onClick.AddListener(delegate { AssignBone(pickerBone, name); });
                y += 22f;
            }
            SetContentHeight(pickerContent, y);
        }

        void AssignBone(HumanBodyBones bone, string transformName)
        {
            boneOverrides[bone] = transformName;
            Log("Assigned " + bone + " -> " + transformName + ". Re-analyzing.");
            ClosePicker();
            Analyze();
        }

        void ClosePicker()
        {
            if (pickerWindow != null) pickerWindow.SetActive(false);
        }

        // ----- physics chain list -----

        void RebuildChainList()
        {
            if (chainContent == null) return;
            ClearChildren(chainContent);
            if (detectedChains == null || detectedChains.Count == 0)
            {
                AddRowLabel(chainContent, 0f, "No sway chains detected.");
                SetContentHeight(chainContent, 24f);
                return;
            }

            float y = 0f;
            for (int i = 0; i < detectedChains.Count; i++)
            {
                GenChain c = detectedChains[i];
                Toggle tg = MakeToggle(chainContent, "Chain_" + i,
                                       c.name + "   (" + c.category + ")", 4f, y,
                                       chainContent.rect.width - 16f, 20f);
                tg.isOn = c.enabled;
                GenChain captured = c;
                tg.onValueChanged.AddListener(delegate (bool v) { captured.enabled = v; });
                y += 22f;
            }
            SetContentHeight(chainContent, y);
        }

        void SetAllChains(bool on)
        {
            if (detectedChains == null) return;
            for (int i = 0; i < detectedChains.Count; i++) detectedChains[i].enabled = on;
            RebuildChainList();
        }

        // ------------------------------------------------------------------ settings

        void LoadSettings()
        {
            try
            {
                Dictionary<string, string> s = VNyanInterface.VNyanInterface.VNyanSettings.loadSettings(SETTINGS_ID);
                if (s == null) return;
                selectedPath = Get(s, "path", null);
                unityProjectPath = Get(s, "unityProject", null);
                lastDir = Get(s, RecentFiles.LastDirKey, null);
                recent = RecentFiles.Parse(Get(s, RecentFiles.SettingsKey, null));
                // Settings from before the list existed: start it with the file used last time.
                if (recent.Count == 0 && !string.IsNullOrEmpty(selectedPath) && File.Exists(selectedPath))
                {
                    RecentFiles.Entry first = new RecentFiles.Entry();
                    first.path = selectedPath; first.loaded = 0;
                    recent.Add(first);
                }
                Debug.Log(LOG + "Recent files: " + recent.Count + " in the list" +
                          (string.IsNullOrEmpty(lastDir) ? "" : ", picker folder " + lastDir) + ".");
                VsfAvatarExport.ConfiguredToolsetDir = Get(s, "toolsetDir", null);
                prepOptions.stripNestedAnimators = GetBool(s, "stripAnimators", true);
                prepOptions.disableConstraints = GetBool(s, "disableConstraints", true);
                genOptions.generateColliders = GetBool(s, "genColliders", true);
                genOptions.includeHair = GetBool(s, "catHair", true);
                genOptions.includeSkirt = GetBool(s, "catSkirt", true);
                genOptions.includeTail = GetBool(s, "catTail", true);
                genOptions.includeEars = GetBool(s, "catEars", true);
                genOptions.includeBreast = GetBool(s, "catBreast", true);
                genOptions.includeMisc = GetBool(s, "catMisc", true);
                genOptions.scale = GetFloat(s, "physScale", 1f);
                convertDynBone = GetBool(s, "convertDynBone", true);
                // Optional: a Warudo install or Creator SDK folder to borrow the uMod runtime
                // from. Not shipped with the plugin because it is licensed middleware.
                UModRelink.ConfiguredPath = Get(s, "umodPath", null);
            }
            catch (Exception e) { Debug.LogWarning(LOG + "loadSettings: " + e.Message); }
        }

        void SaveSettings()
        {
            try
            {
                Dictionary<string, string> s = new Dictionary<string, string>();
                if (!string.IsNullOrEmpty(selectedPath)) s["path"] = selectedPath;
                if (recent.Count > 0) s[RecentFiles.SettingsKey] = RecentFiles.Serialize(recent);
                if (!string.IsNullOrEmpty(lastDir)) s[RecentFiles.LastDirKey] = lastDir;
                s["stripAnimators"] = prepOptions.stripNestedAnimators ? "1" : "0";
                s["disableConstraints"] = prepOptions.disableConstraints ? "1" : "0";
                s["genColliders"] = genOptions.generateColliders ? "1" : "0";
                s["catHair"] = genOptions.includeHair ? "1" : "0";
                s["catSkirt"] = genOptions.includeSkirt ? "1" : "0";
                s["catTail"] = genOptions.includeTail ? "1" : "0";
                s["catEars"] = genOptions.includeEars ? "1" : "0";
                s["catBreast"] = genOptions.includeBreast ? "1" : "0";
                s["catMisc"] = genOptions.includeMisc ? "1" : "0";
                s["physScale"] = genOptions.scale.ToString("0.###", CultureInfo.InvariantCulture);
                s["convertDynBone"] = convertDynBone ? "1" : "0";
                if (!string.IsNullOrEmpty(UModRelink.ConfiguredPath)) s["umodPath"] = UModRelink.ConfiguredPath;
                if (!string.IsNullOrEmpty(unityProjectPath)) s["unityProject"] = unityProjectPath;
                if (!string.IsNullOrEmpty(VsfAvatarExport.ConfiguredToolsetDir)) s["toolsetDir"] = VsfAvatarExport.ConfiguredToolsetDir;
                VNyanInterface.VNyanInterface.VNyanSettings.saveSettings(SETTINGS_ID, s);
            }
            catch (Exception e) { Debug.LogWarning(LOG + "saveSettings: " + e.Message); }
        }

        static string Get(Dictionary<string, string> s, string k, string d)
        {
            string v; return s.TryGetValue(k, out v) ? v : d;
        }
        static bool GetBool(Dictionary<string, string> s, string k, bool d)
        {
            string v; return s.TryGetValue(k, out v) ? v == "1" : d;
        }
        static float GetFloat(Dictionary<string, string> s, string k, float d)
        {
            string v; float f;
            if (s.TryGetValue(k, out v) && float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) return f;
            return d;
        }

        bool CategoryEnabled(string cat)
        {
            switch (cat)
            {
                case "Hair": return genOptions.includeHair;
                case "Skirt": return genOptions.includeSkirt;
                case "Tail": return genOptions.includeTail;
                case "Ears": return genOptions.includeEars;
                case "Breast": return genOptions.includeBreast;
                default: return genOptions.includeMisc;
            }
        }

        void SetCategory(string cat, bool v)
        {
            switch (cat)
            {
                case "Hair": genOptions.includeHair = v; break;
                case "Skirt": genOptions.includeSkirt = v; break;
                case "Tail": genOptions.includeTail = v; break;
                case "Ears": genOptions.includeEars = v; break;
                case "Breast": genOptions.includeBreast = v; break;
                default: genOptions.includeMisc = v; break;
            }
        }

        // ------------------------------------------------------------------ misc UI helpers

        void ShowCover()
        {
            if (coverTex != null) { Destroy(coverTex); coverTex = null; }
            coverTex = container != null ? container.LoadCover() : null;
            if (coverImage != null)
            {
                coverImage.texture = coverTex;
                coverImage.enabled = coverTex != null;
            }
            if (modInfoLabel != null && container != null)
            {
                modInfoLabel.text = container.DisplayName + "\n" +
                                    (string.IsNullOrEmpty(container.author) ? "" : "by " + container.author + "\n") +
                                    "v" + container.modVersion + "  |  Unity " + container.unityVersion;
            }
        }

        void Log(string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            log.AppendLine(s);
            Debug.Log(LOG + s);
        }

        void Flush()
        {
            if (statusLabel != null) statusLabel.text = log.ToString();
        }

        T Find<T>(string name) where T : Component
        {
            Transform t = FindDeep(window != null ? window.transform : null, name);
            return t != null ? t.GetComponent<T>() : null;
        }

        GameObject FindGO(string name)
        {
            Transform t = FindDeep(window != null ? window.transform : null, name);
            return t != null ? t.gameObject : null;
        }

        RectTransform FindRect(string name)
        {
            Transform t = FindDeep(window != null ? window.transform : null, name);
            return t as RectTransform;
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform r = FindDeep(root.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }

        void WireButton(string name, UnityEngine.Events.UnityAction action)
        {
            Button b = Find<Button>(name);
            if (b != null) b.onClick.AddListener(action);
        }

        void BindToggle(string name, bool initial, UnityEngine.Events.UnityAction<bool> action)
        {
            Toggle t = Find<Toggle>(name);
            if (t == null) return;
            t.isOn = initial;
            t.onValueChanged.AddListener(action);
        }

        /// <summary>
        /// Sliders always ship with a manual-entry box; the box only writes back on submit so
        /// typing does not fight the slider, and the slider skips updating a focused box.
        /// </summary>
        void BindSlider(string key, float initial, float min, float max, UnityEngine.Events.UnityAction<float> action)
        {
            Slider s = Find<Slider>("Slider_" + key);
            InputField f = Find<InputField>("Value_" + key);
            if (s == null) return;
            s.minValue = min; s.maxValue = max; s.value = initial;
            sliders[key] = s;
            if (f != null)
            {
                valueFields[key] = f;
                f.text = initial.ToString("0.##", CultureInfo.InvariantCulture);
                f.onEndEdit.AddListener(delegate (string txt)
                {
                    float v;
                    if (!float.TryParse(txt, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return;
                    v = Mathf.Clamp(v, s.minValue, s.maxValue);
                    s.value = v;
                });
            }
            s.onValueChanged.AddListener(delegate (float v)
            {
                InputField fld;
                if (valueFields.TryGetValue(key, out fld) && fld != null && !fld.isFocused)
                    fld.text = v.ToString("0.##", CultureInfo.InvariantCulture);
                action(v);
            });
        }

        static void ClearChildren(RectTransform rt)
        {
            if (rt == null) return;
            for (int i = rt.childCount - 1; i >= 0; i--) KillGo(rt.GetChild(i).gameObject);
        }

        // Destroy at run time, DestroyImmediate in the editor (the offline picture test).
        static void KillGo(GameObject go)
        {
            if (go == null) return;
            // Destroy only takes effect at the end of the frame, so switch it off first: the chip pass that
            // follows must not see it.
            go.SetActive(false);
            if (Application.isPlaying) Destroy(go); else DestroyImmediate(go);
        }

        static void SetContentHeight(RectTransform rt, float h)
        {
            if (rt == null) return;
            rt.sizeDelta = new Vector2(rt.sizeDelta.x, Mathf.Max(h + 8f, 40f));
        }

        void AddRowLabel(RectTransform parent, float y, string text)
        {
            MakeLabel(parent, "Row", text, 4f, y, parent.rect.width - 16f, 22f);
        }

        Text MakeLabel(Transform parent, string name, string text, float x, float y, float w, float h)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
            Text t = go.AddComponent<Text>();
            t.font = uiFont; t.fontSize = 12; t.text = text;
            t.alignment = TextAnchor.MiddleLeft;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.color = new Color(0.88f, 0.9f, 0.95f);
            return t;
        }

        Button MakeButton(Transform parent, string name, string label, float x, float y, float w, float h)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
            Image img = go.AddComponent<Image>();
            img.color = new Color(0.24f, 0.26f, 0.34f, 0.95f);
            Button b = go.AddComponent<Button>();
            b.targetGraphic = img;
            Text t = MakeLabel(rt, "Text", label, 0f, 0f, w, h);
            t.alignment = TextAnchor.MiddleCenter;
            return b;
        }

        Toggle MakeToggle(Transform parent, string name, string label, float x, float y, float w, float h)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);

            GameObject boxGo = new GameObject("Box", typeof(RectTransform));
            RectTransform box = boxGo.GetComponent<RectTransform>();
            box.SetParent(rt, false);
            box.anchorMin = new Vector2(0f, 1f); box.anchorMax = new Vector2(0f, 1f); box.pivot = new Vector2(0f, 1f);
            box.anchoredPosition = new Vector2(0f, -2f);
            box.sizeDelta = new Vector2(16f, 16f);
            Image bg = boxGo.AddComponent<Image>();
            bg.color = new Color(0.18f, 0.2f, 0.26f, 1f);

            GameObject markGo = new GameObject("Check", typeof(RectTransform));
            RectTransform mark = markGo.GetComponent<RectTransform>();
            mark.SetParent(box, false);
            mark.anchorMin = Vector2.zero; mark.anchorMax = Vector2.one;
            mark.offsetMin = new Vector2(3f, 3f); mark.offsetMax = new Vector2(-3f, -3f);
            Image check = markGo.AddComponent<Image>();
            check.color = new Color(0.45f, 0.72f, 1f, 1f);

            MakeLabel(rt, "Text", label, 20f, 0f, w - 22f, h);

            Toggle tg = go.AddComponent<Toggle>();
            tg.targetGraphic = bg;
            tg.graphic = check;
            return tg;
        }
    }
}
