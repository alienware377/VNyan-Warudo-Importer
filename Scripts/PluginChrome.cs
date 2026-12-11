using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace WarudoImporter
{
    /// <summary>
    /// Window chrome shared by all of our VNyan plugins (the same file in each plugin, in that
    /// plugin's namespace; keep the copies identical apart from the namespace line):
    ///  - one identical "X" close button at the window's top-right corner,
    ///  - hiding any other Close button and letting the buttons on its row take its space,
    ///  - a GitHub update check: a green "Update vX" button opens a small popup that can install the
    ///    update (download, check, then a helper script copies it in after VNyan closes) or open the release page.
    /// C# 5 only (some plugins compile with -langversion:5). Needs UnityEngine.UnityWebRequestModule; the updater also uses System.Diagnostics.Process and SHA256.
    /// </summary>
    internal static class PluginChrome
    {
        public const string CloseXName = "Button_CloseX";
        public const string UpdateName = "Button_UpdateAvailable";

        // the one X look, used by every plugin: the light default-skin "X" the Warudo and VRChat
        // importers already had (26x24, 12 px from the right edge, 8 px from the top)
        public const float XSize = 26f, XHeight = 24f, XInset = 12f, XTop = 8f;
        static readonly Color XInk = new Color(0.05f, 0.05f, 0.07f, 1f);
        static readonly Color UpdBg = new Color(0.16f, 0.52f, 0.30f, 1f);

        // ------------------------------------------------------------------ X close button

        /// <summary>
        /// Creates (or re-wires) the X at the top-right of <paramref name="window"/>. Safe to
        /// call more than once. <paramref name="font"/> may be null (builtin LegacyRuntime is used).
        /// </summary>
        public static Button EnsureCloseX(RectTransform window, UnityAction onClose, Font font)
        {
            if (window == null) return null;
            Transform found = window.Find(CloseXName);
            Button b = found != null ? found.GetComponent<Button>() : null;
            if (b == null)
            {
                GameObject go = new GameObject(CloseXName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                RectTransform rt = go.GetComponent<RectTransform>();
                rt.SetParent(window, false);
                Image img = go.GetComponent<Image>();
                img.color = Color.white;
                Sprite skin = UiSprite();
                if (skin != null) { img.sprite = skin; img.type = Image.Type.Sliced; }
                b = go.AddComponent<Button>();
                b.targetGraphic = img;
                ColorBlock cb = ColorBlock.defaultColorBlock;   // DefaultControls tint: 1 / 0.96 / 0.78
                b.colors = cb;
                Text t = MakeText(go.transform, "X", font, 13, FontStyle.Normal);
                t.color = XInk;
            }
            RectTransform r = (RectTransform)b.transform;
            r.anchorMin = new Vector2(1f, 1f);
            r.anchorMax = new Vector2(1f, 1f);
            r.pivot = new Vector2(1f, 1f);
            r.sizeDelta = new Vector2(XSize, XHeight);
            r.anchoredPosition = new Vector2(-XInset, -XTop);
            b.onClick.RemoveAllListeners();
            if (onClose != null) b.onClick.AddListener(onClose);
            r.SetAsLastSibling();
            WindowPlacer.Attach(window);
            return b;
        }

        /// <summary>
        /// Hides the named Close buttons (anywhere under the window) and lets the other buttons
        /// on the same row spread over the freed space. Hidden, not destroyed, so code that
        /// still holds a reference keeps working. Returns how many were hidden.
        /// </summary>
        public static int HideOtherClose(RectTransform window, params string[] names)
        {
            if (window == null || names == null) return 0;
            int n = 0;
            foreach (string name in names)
            {
                foreach (RectTransform rt in window.GetComponentsInChildren<RectTransform>(true))
                {
                    if (rt == null || rt.name != name || rt.name == CloseXName || !rt.gameObject.activeSelf) continue;
                    RespaceRowWithout(rt);
                    rt.gameObject.SetActive(false);
                    n++;
                }
            }
            return n;
        }

        // Buttons sharing the row (same parent, anchors, pivot, y and height) are spread evenly
        // over the row's old span, keeping the old gap between them.
        static void RespaceRowWithout(RectTransform gone)
        {
            RectTransform parent = gone.parent as RectTransform;
            if (parent == null) return;
            var row = new List<RectTransform>();
            for (int i = 0; i < parent.childCount; i++)
            {
                RectTransform c = parent.GetChild(i) as RectTransform;
                if (c == null || !c.gameObject.activeSelf || c.GetComponent<Button>() == null) continue;
                if (c.anchorMin != gone.anchorMin || c.anchorMax != gone.anchorMax || c.pivot != gone.pivot) continue;
                if (Mathf.Abs(c.anchoredPosition.y - gone.anchoredPosition.y) > 1f || Mathf.Abs(c.sizeDelta.y - gone.sizeDelta.y) > 1f) continue;
                if (Mathf.Abs(c.anchorMin.x - c.anchorMax.x) > 0.001f) return;   // stretched rows: leave alone
                row.Add(c);
            }
            if (row.Count < 2) return;
            row.Sort(delegate (RectTransform a, RectTransform b) { return a.anchoredPosition.x.CompareTo(b.anchoredPosition.x); });
            float left = float.MaxValue, right = float.MinValue, widthSum = 0f;
            foreach (RectTransform c in row)
            {
                float l = c.anchoredPosition.x - c.pivot.x * c.sizeDelta.x;
                left = Mathf.Min(left, l);
                right = Mathf.Max(right, l + c.sizeDelta.x);
                widthSum += c.sizeDelta.x;
            }
            float gap = Mathf.Max(0f, (right - left - widthSum) / (row.Count - 1));
            row.Remove(gone);
            int k = row.Count;
            float w = (right - left - gap * (k - 1)) / k;
            for (int i = 0; i < k; i++)
            {
                RectTransform c = row[i];
                c.sizeDelta = new Vector2(w, c.sizeDelta.y);
                float l = left + i * (w + gap);
                c.anchoredPosition = new Vector2(l + c.pivot.x * w, c.anchoredPosition.y);
            }
        }

        static Sprite uiSprite;
        static bool uiSpriteTried;

        /// <summary>Unity's built-in button skin (the one DefaultControls uses), or null.</summary>
        static Sprite UiSprite()
        {
            if (uiSpriteTried) return uiSprite;
            uiSpriteTried = true;
            try { uiSprite = Resources.GetBuiltinResource<Sprite>("UI/Skin/UISprite.psd"); } catch { uiSprite = null; }
            if (uiSprite == null)
                foreach (Sprite s in Resources.FindObjectsOfTypeAll<Sprite>())
                    if (s != null && s.name == "UISprite") { uiSprite = s; break; }
            return uiSprite;
        }

        // ------------------------------------------------------------------ update check and install

        /// <summary>
        /// Checks GitHub (at most every 6 hours, cached between launches) for a release newer
        /// than <paramref name="current"/> and, when there is one, shows an "Update vX" button
        /// left of the X (<paramref name="extraRightInset"/> = room taken by other header controls
        /// between the X and the badge). Clicking it opens a small popup: "Install update" downloads
        /// the release zip, checks it, and a helper copies it in once VNyan has closed;
        /// "What's new" opens the release page. Quiet on any problem; never blocks the plugin.
        /// </summary>
        public static void CheckForUpdate(MonoBehaviour host, RectTransform window, string repo, string current,
                                          string logTag, Font font, float extraRightInset)
        {
            CheckForUpdate(host, window, repo, current, logTag, font, extraRightInset, null);
        }

        /// <param name="onBadge">Called with the badge once it is shown and again whenever its width changes (to make room in a crowded header). May be null.</param>
        public static void CheckForUpdate(MonoBehaviour host, RectTransform window, string repo, string current,
                                          string logTag, Font font, float extraRightInset, Action<RectTransform> onBadge)
        {
            if (host == null || string.IsNullOrEmpty(repo)) return;
            try
            {
                UpdateUi ui = new UpdateUi(host, window, repo, current, logTag, font, extraRightInset, onBadge);
                host.StartCoroutine(ui.Run());
            }
            catch (Exception e) { Debug.Log(logTag + "update check not started: " + e.Message); }
        }

        /// <summary>Highest version among the published (non-prerelease) releases in a /releases JSON list.</summary>
        static string NewestTag(string json)
        {
            if (string.IsNullOrEmpty(json)) return "";
            MatchCollection tags = Regex.Matches(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
            string best = "";
            for (int i = 0; i < tags.Count; i++)
            {
                int start = tags[i].Index;
                int end = i + 1 < tags.Count ? tags[i + 1].Index : json.Length;
                string seg = json.Substring(start, end - start);
                if (Regex.IsMatch(seg, "\"prerelease\"\\s*:\\s*true") || Regex.IsMatch(seg, "\"draft\"\\s*:\\s*true")) continue;
                string t = tags[i].Groups[1].Value;
                if (best.Length == 0 || IsNewer(t, best)) best = t;
            }
            return best;
        }

        /// <summary>True when version <paramref name="a"/> is higher than <paramref name="b"/> ("v2.10.0" &gt; "v2.9.3").</summary>
        public static bool IsNewer(string a, string b)
        {
            int[] x = Parse(a), y = Parse(b);
            for (int i = 0; i < 4; i++)
            {
                if (x[i] != y[i]) return x[i] > y[i];
            }
            return false;
        }

        static int[] Parse(string v)
        {
            var r = new int[4];
            if (string.IsNullOrEmpty(v)) return r;
            Match m = Regex.Match(v, "(\\d+)(?:\\.(\\d+))?(?:\\.(\\d+))?(?:\\.(\\d+))?");
            for (int i = 0; i < 4; i++)
            {
                int n;
                if (m.Success && m.Groups[i + 1].Success && int.TryParse(m.Groups[i + 1].Value, out n)) r[i] = n;
            }
            return r;
        }

        static readonly Color PopBg = new Color(0.09f, 0.27f, 0.16f, 0.98f);
        static readonly Color GreyBtn = new Color(0.30f, 0.34f, 0.36f, 1f);
        const string DoneName = "Label_UpdateDone";
        const string PopupName = "Panel_UpdatePopup";

        /// <summary>Everything one plugin window shows about updates: badge, popup, download, queue.</summary>
        sealed class UpdateUi
        {
            readonly MonoBehaviour host;
            readonly RectTransform window;
            readonly string repo, current, logTag;
            readonly Font font;
            readonly float inset;
            readonly Action<RectTransform> onBadge;

            string dir, key, vnyan, own = "", asmName = "";
            bool dev, setupOk;
            string tag = "", releaseUrl = "", failNote;
            RectTransform badge;
            Text badgeText;
            Image badgeImg;
            int badgeMode;            // 0 = plain text, 1 = opens the popup
            bool badgeAnnounced;
            GameObject popup;
            bool busy;

            // outcome of the small steps (iterators cannot return values)
            string stepErr, stepPath, stepSha, stepFolders;
            long stepSize;

            public UpdateUi(MonoBehaviour host, RectTransform window, string repo, string current, string logTag, Font font,
                            float inset, Action<RectTransform> onBadge)
            {
                this.host = host; this.window = window; this.repo = repo; this.current = current;
                this.logTag = logTag; this.font = font; this.inset = inset; this.onBadge = onBadge;
                UpdateCore.Log = delegate (string s) { Debug.Log(logTag + s); };
            }

            void Say(string s) { Debug.Log(logTag + s); }

            // a message that already points to install.bat does not need the second sentence
            static string FailNote(string msg)
            {
                if (msg.IndexOf("install.bat", StringComparison.OrdinalIgnoreCase) >= 0) return "Update failed: " + msg + ".";
                return "Update failed: " + msg + ". Download it from the release page.";
            }

            void Init()
            {
                dir = Path.GetFullPath(Path.Combine(Application.persistentDataPath, "PluginUpdates"));
                Directory.CreateDirectory(dir);
                key = repo.Replace('/', '_');
                dev = UpdateCore.DevBase(dir) != null;
                vnyan = Path.GetFullPath(Directory.GetParent(Application.dataPath).FullName);
                System.Reflection.Assembly asm = typeof(PluginChrome).Assembly;
                asmName = asm.GetName().Name;
                own = UpdateCore.FindOwnFolder(asm, vnyan);
                setupOk = true;
            }

            public IEnumerator Run()
            {
                try { Init(); }
                catch (Exception e) { setupOk = false; Say("update setup failed: " + e.Message); }

                bool pending = false;
                if (setupOk)
                {
                    try { ShowLastResult(); } catch (Exception e) { Say("update result: " + e.Message); }
                    try { pending = CheckPending(); } catch (Exception e) { Say("update queue: " + e.Message); }
                }
                if (pending) ShowReady();
                else
                {
                    IEnumerator c = Check();
                    while (c.MoveNext()) yield return c.Current;
                }
                if (failNote != null)
                {
                    try { OpenPopup(failNote, true); } catch (Exception e) { Say("update popup: " + e.Message); }
                }
                else if (nudge != null)
                {
                    try { ShowNudge(nudge); } catch (Exception e) { Say("update popup: " + e.Message); }
                }
            }

            // ---- the check (cached 6 h)

            IEnumerator Check()
            {
                string newest = null;
                string cache = null;
                if (setupOk)
                {
                    try
                    {
                        cache = Path.Combine(dir, key + ".txt");
                        if (File.Exists(cache))
                        {
                            string[] lines = File.ReadAllLines(cache);
                            long ticks;
                            if (lines.Length >= 2 && long.TryParse(lines[0], out ticks) &&
                                (DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc)).TotalHours < 6.0)
                                newest = lines[1];
                        }
                    }
                    catch { cache = null; }
                }

                if (newest == null)
                {
                    UnityWebRequest req = UnityWebRequest.Get(UpdateCore.ReleasesUrl(dir, repo));
                    req.SetRequestHeader("User-Agent", "VNyan-plugin-update-check");
                    req.SetRequestHeader("Accept", "application/vnd.github+json");
                    req.timeout = 15;
                    yield return req.SendWebRequest();
                    bool ok = req.result == UnityWebRequest.Result.Success;
                    string body = ok ? req.downloadHandler.text : "";
                    long code = req.responseCode;
                    req.Dispose();
                    if (!ok && code != 404)
                    {
                        Say("update check skipped (" + (code > 0 ? "HTTP " + code : "offline") + ").");
                        yield break;
                    }
                    newest = ok ? NewestTag(body) : "";
                    try { if (cache != null) File.WriteAllLines(cache, new[] { DateTime.UtcNow.Ticks.ToString(), newest ?? "" }); } catch { }
                }

                RecordInstalled();
                if (string.IsNullOrEmpty(newest)) yield break;   // no releases published
                if (!IsNewer(newest, current))
                {
                    Say("up to date (" + current + ", newest release " + newest + ").");
                    yield break;
                }
                tag = newest;
                releaseUrl = "https://github.com/" + repo + "/releases/tag/" + Uri.EscapeDataString(tag);
                Say("update available: " + tag + " (installed " + current + ") " + releaseUrl);
                ShowAvailable();
            }

            // ---- the other plugins: is one of them behind too?

            string nudge;

            // which version of this plugin is installed, so the other plugins can tell whether it is behind
            void RecordInstalled()
            {
                if (!setupOk) return;
                try
                {
                    string d = Path.Combine(dir, "installed");
                    Directory.CreateDirectory(d);
                    File.WriteAllText(Path.Combine(d, key + ".txt"), current ?? "");
                }
                catch { }
            }

            // "Updates are also waiting for A, B. ..." or null when every other plugin is current
            string OthersNote()
            {
                if (!setupOk) return null;
                List<string> names = OthersWithUpdates(dir, key);
                if (names.Count == 0) return null;
                bool one = names.Count == 1;
                return (one ? "An update is also waiting for " : "Updates are also waiting for ") + string.Join(", ", names.ToArray()) +
                       (one ? ". Open its window to install it." : ". Open their windows to install them.");
            }

            // plugins that recorded their installed version and whose newest known release is newer
            static List<string> OthersWithUpdates(string dir, string self)
            {
                var l = new List<string>();
                try
                {
                    string d = Path.Combine(dir, "installed");
                    if (!Directory.Exists(d)) return l;
                    foreach (string f in Directory.GetFiles(d, "*.txt"))
                    {
                        string k = Path.GetFileNameWithoutExtension(f);
                        if (string.Equals(k, self, StringComparison.OrdinalIgnoreCase)) continue;
                        string cur = File.ReadAllText(f).Trim();
                        string cache = Path.Combine(dir, k + ".txt");
                        if (cur.Length == 0 || !File.Exists(cache)) continue;
                        string[] lines = File.ReadAllLines(cache);
                        if (lines.Length >= 2 && lines[1].Trim().Length > 0 && IsNewer(lines[1].Trim(), cur)) l.Add(PrettyName(k));
                    }
                }
                catch { }
                l.Sort(StringComparer.OrdinalIgnoreCase);
                return l;
            }

            // "alienware377_VNyan-Touch-Camera" -> "Touch Camera"
            static string PrettyName(string key)
            {
                int u = key.IndexOf('_');
                string n = u >= 0 ? key.Substring(u + 1) : key;
                if (n.StartsWith("VNyan-", StringComparison.OrdinalIgnoreCase)) n = n.Substring(6);
                return n.Replace('-', ' ');
            }

            // after an update went in: a short note that other plugins are behind too
            void ShowNudge(string text)
            {
                ClosePopup();
                if (window == null) return;
                Transform old = window.Find(PopupName);
                if (old != null) UnityEngine.Object.Destroy(old.gameObject);
                float W = Mathf.Min(272f, window.rect.width - 2f * XInset);
                float pad = 12f, iw = W - 2f * pad;
                float H = pad + 18f + 4f + 52f + 6f + 26f + pad;
                GameObject go = new GameObject(PopupName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                RectTransform rt = go.GetComponent<RectTransform>();
                rt.SetParent(window, false);
                rt.anchorMin = new Vector2(1f, 1f);
                rt.anchorMax = new Vector2(1f, 1f);
                rt.pivot = new Vector2(1f, 1f);
                rt.sizeDelta = new Vector2(W, H);
                rt.anchoredPosition = new Vector2(-XInset, -(XTop + XHeight + 6f));
                go.GetComponent<Image>().color = PopBg;
                float y = -pad;
                MakeLabel(rt, "Other plugins", font, 12, FontStyle.Bold, pad, y, iw, 18f, Color.white);
                y -= 22f;
                MakeLabel(rt, text, font, 11, FontStyle.Normal, pad, y, iw, 52f, new Color(0.88f, 0.96f, 0.90f, 1f));
                y -= 58f;
                MakeButton(rt, "OK", font, pad, y, iw, 26f, GreyBtn, delegate
                {
                    try { ClosePopup(); } catch (Exception e) { Say("update popup: " + e.Message); }
                });
                popup = go;
                rt.SetAsLastSibling();
            }

            // ---- what the last run of the helper said

            void ShowLastResult()
            {
                string rp = Path.Combine(Path.Combine(dir, "results"), key + ".txt");
                if (!File.Exists(rp)) return;
                Dictionary<string, string> kv = UpdateCore.ReadKv(rp);
                string time, status, rtag, msg;
                kv.TryGetValue("time", out time);
                kv.TryGetValue("status", out status);
                kv.TryGetValue("tag", out rtag);
                kv.TryGetValue("message", out msg);
                time = time ?? ""; status = status ?? ""; rtag = rtag ?? ""; msg = msg ?? "";
                string seen = Path.Combine(Path.Combine(dir, "results"), key + ".seen-" + UpdateCore.SafeFile(asmName));
                try { if (File.Exists(seen) && File.ReadAllText(seen).Trim() == time) return; } catch { }
                try { File.WriteAllText(seen, time); } catch { }
                if (status == "ok")
                {
                    if (rtag.Length > 0 && !IsNewer(rtag, current))
                    {
                        Say("updated to " + rtag + ".");
                        ShowDone("Updated to " + rtag);
                        nudge = OthersNote();
                    }
                    else Say("the helper installed " + rtag + " but this plugin still reports " + current + ".");
                }
                else
                {
                    if (msg.Length == 0) msg = "the update could not be installed";
                    Say("update to " + rtag + " failed: " + msg);
                    if (rtag.Length > 0)
                    {
                        tag = rtag;
                        releaseUrl = "https://github.com/" + repo + "/releases/tag/" + Uri.EscapeDataString(tag);
                    }
                    else releaseUrl = "https://github.com/" + repo + "/releases";
                    failNote = FailNote(msg);
                }
            }

            // an update was queued earlier and is waiting for VNyan to close
            bool CheckPending()
            {
                string pdir = Path.Combine(dir, "pending");
                if (!Directory.Exists(pdir)) return false;
                string bestTag = null;
                foreach (string f in Directory.GetFiles(pdir, "*.job"))
                {
                    if (!f.EndsWith(".job", StringComparison.OrdinalIgnoreCase)) continue;
                    Dictionary<string, string> kv = UpdateCore.ReadKv(f);
                    string r, t;
                    kv.TryGetValue("repo", out r);
                    kv.TryGetValue("tag", out t);
                    if (r == null || t == null || !r.Equals(repo, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!IsNewer(t, current))
                    {
                        // already installed some other way: set the old job aside so it cannot downgrade anything
                        UpdateCore.MoveJobAway(dir, f, "stale");
                        Say("set aside a queued update to " + t + " (installed " + current + ").");
                        continue;
                    }
                    if (bestTag == null || IsNewer(t, bestTag)) bestTag = t;
                }
                if (bestTag == null) return false;
                tag = bestTag;
                releaseUrl = "https://github.com/" + repo + "/releases/tag/" + Uri.EscapeDataString(tag);
                Say("update " + tag + " is queued, it installs when VNyan closes.");
                StartApplyHelper();
                return true;
            }

            void StartApplyHelper()
            {
                int pid = 0;
                long start = 0;
                try
                {
                    System.Diagnostics.Process me = System.Diagnostics.Process.GetCurrentProcess();
                    pid = me.Id;
                    try { start = me.StartTime.ToUniversalTime().Ticks; } catch { start = 0; }
                }
                catch { }
                System.Diagnostics.Process p = UpdateCore.StartApply(dir, pid, start);
                if (p == null) Say("could not start the update helper.");
            }

            // ---- badge

            void ShowAvailable() { SetBadge("Update " + tag, 112f, UpdBg, 1); }
            void ShowReady() { SetBadge("Restart VNyan to finish", 156f, UpdBg, 0); }

            void EnsureBadge()
            {
                if (badge != null || window == null) return;
                Transform old = window.Find(UpdateName);
                if (old != null) UnityEngine.Object.Destroy(old.gameObject);
                GameObject go = new GameObject(UpdateName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                RectTransform rt = go.GetComponent<RectTransform>();
                rt.SetParent(window, false);
                rt.anchorMin = new Vector2(1f, 1f);
                rt.anchorMax = new Vector2(1f, 1f);
                rt.pivot = new Vector2(1f, 1f);
                rt.sizeDelta = new Vector2(112f, XHeight);
                rt.anchoredPosition = new Vector2(-(XInset + XSize + 6f + inset), -XTop);
                badgeImg = go.GetComponent<Image>();
                badgeImg.color = UpdBg;
                Button b = go.AddComponent<Button>();
                b.targetGraphic = badgeImg;
                ColorBlock cb = b.colors;
                cb.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f);
                cb.colorMultiplier = 1.3f;
                b.colors = cb;
                badgeText = MakeText(go.transform, "", font, 11, FontStyle.Bold);
                badgeText.color = Color.white;
                b.onClick.AddListener(delegate
                {
                    try { if (badgeMode == 1 && !busy) { if (popup != null) ClosePopup(); else OpenPopup(OthersNote(), false); } }
                    catch (Exception e) { Say("update button: " + e.Message); }
                });
                badge = rt;
                rt.SetAsLastSibling();
            }

            void SetBadge(string text, float width, Color color, int mode)
            {
                EnsureBadge();
                if (badge == null) return;
                badgeMode = mode;
                if (badgeText.text != text) badgeText.text = text;
                badgeImg.color = color;
                bool changed = !badgeAnnounced || Mathf.Abs(badge.sizeDelta.x - width) > 0.5f;
                badge.sizeDelta = new Vector2(width, XHeight);
                if (changed)
                {
                    badgeAnnounced = true;
                    if (onBadge != null)
                    {
                        try { onBadge(badge); } catch (Exception e) { Say("update badge layout: " + e.Message); }
                    }
                }
            }

            void ShowDone(string text)
            {
                if (window == null) return;
                Transform old = window.Find(DoneName);
                if (old != null) UnityEngine.Object.Destroy(old.gameObject);
                GameObject go = new GameObject(DoneName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                RectTransform rt = go.GetComponent<RectTransform>();
                rt.SetParent(window, false);
                rt.anchorMin = new Vector2(1f, 1f);
                rt.anchorMax = new Vector2(1f, 1f);
                rt.pivot = new Vector2(1f, 1f);
                rt.sizeDelta = new Vector2(130f, XHeight);
                rt.anchoredPosition = new Vector2(-(XInset + XSize + 6f + inset), -XTop);
                go.GetComponent<Image>().color = UpdBg;
                go.GetComponent<Image>().raycastTarget = false;
                Text t = MakeText(go.transform, text, font, 11, FontStyle.Bold);
                t.color = Color.white;
                rt.SetAsLastSibling();
                host.StartCoroutine(Remove(go, 8f));
            }

            IEnumerator Remove(GameObject go, float seconds)
            {
                yield return new WaitForSecondsRealtime(seconds);
                if (go != null) UnityEngine.Object.Destroy(go);
            }

            // ---- popup

            void ClosePopup()
            {
                if (popup != null) UnityEngine.Object.Destroy(popup);
                popup = null;
            }

            void OpenPopup(string note, bool isError)
            {
                ClosePopup();
                if (window == null) return;
                Transform old = window.Find(PopupName);
                if (old != null) UnityEngine.Object.Destroy(old.gameObject);
                float W = Mathf.Min(272f, window.rect.width - 2f * XInset);
                bool hasNote = !string.IsNullOrEmpty(note);
                float pad = 12f, iw = W - 2f * pad;
                float H = pad + 18f + 4f + 44f + (hasNote ? 52f : 0f) + 6f + 26f + pad;

                GameObject go = new GameObject(PopupName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                RectTransform rt = go.GetComponent<RectTransform>();
                rt.SetParent(window, false);
                rt.anchorMin = new Vector2(1f, 1f);
                rt.anchorMax = new Vector2(1f, 1f);
                rt.pivot = new Vector2(1f, 1f);
                rt.sizeDelta = new Vector2(W, H);
                rt.anchoredPosition = new Vector2(-XInset, -(XTop + XHeight + 6f));
                go.GetComponent<Image>().color = PopBg;

                float y = -pad;
                MakeLabel(rt, "Update " + tag, font, 12, FontStyle.Bold, pad, y, iw - 26f, 18f, Color.white);
                y -= 22f;
                MakeLabel(rt, "Install update downloads it now. It is put in place when you close VNyan, so start VNyan again afterwards.",
                          font, 11, FontStyle.Normal, pad, y, iw, 44f, new Color(0.88f, 0.96f, 0.90f, 1f));
                y -= 44f;
                if (hasNote)
                {
                    MakeLabel(rt, note, font, 11, FontStyle.Normal, pad, y, iw, 52f,
                              isError ? new Color(1f, 0.80f, 0.74f, 1f) : Color.white);
                    y -= 52f;
                }
                y -= 6f;
                float bw = (iw - 8f) * 0.5f;
                MakeButton(rt, isError ? "Try again" : "Install update", font, pad, y, bw, 26f, UpdBg, delegate
                {
                    try { ClosePopup(); host.StartCoroutine(Install()); }
                    catch (Exception e) { Say("update install: " + e.Message); }
                });
                MakeButton(rt, "What's new", font, pad + bw + 8f, y, bw, 26f, GreyBtn, delegate
                {
                    try { Application.OpenURL(releaseUrl); } catch (Exception e) { Say("update link: " + e.Message); }
                });

                // the same light X as the window's
                GameObject xo = new GameObject("X", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                RectTransform xr = xo.GetComponent<RectTransform>();
                xr.SetParent(rt, false);
                xr.anchorMin = new Vector2(1f, 1f);
                xr.anchorMax = new Vector2(1f, 1f);
                xr.pivot = new Vector2(1f, 1f);
                xr.sizeDelta = new Vector2(22f, 18f);
                xr.anchoredPosition = new Vector2(-8f, -8f);
                Image xi = xo.GetComponent<Image>();
                xi.color = Color.white;
                Sprite skin = UiSprite();
                if (skin != null) { xi.sprite = skin; xi.type = Image.Type.Sliced; }
                Button xb = xo.AddComponent<Button>();
                xb.targetGraphic = xi;
                xb.colors = ColorBlock.defaultColorBlock;
                Text xt = MakeText(xo.transform, "X", font, 11, FontStyle.Normal);
                xt.color = XInk;
                xb.onClick.AddListener(delegate { try { ClosePopup(); } catch (Exception e) { Say("update popup: " + e.Message); } });

                popup = go;
                rt.SetAsLastSibling();
            }

            // ---- install

            void Fail(string err)
            {
                busy = false;
                Say("update failed: " + err);
                try
                {
                    if (tag.Length > 0) ShowAvailable();
                    OpenPopup(FailNote(err), true);
                }
                catch (Exception e) { Say("update popup: " + e.Message); }
            }

            IEnumerator Install()
            {
                if (busy) yield break;
                busy = true;
                if (!setupOk || tag.Length == 0) { Fail("the update could not be prepared"); yield break; }
                SetBadge("Checking update", 112f, UpdBg, 0);

                // already queued by another plugin of the same release?
                string existingJob = null;
                try { if (File.Exists(UpdateCore.JobPath(dir, repo, tag))) existingJob = UpdateCore.JobPath(dir, repo, tag); } catch { }
                if (existingJob != null)
                {
                    Say("update " + tag + " is already queued.");
                    try { StartApplyHelper(); } catch (Exception e) { Say("update helper: " + e.Message); }
                    busy = false;
                    ShowReady();
                    yield break;
                }

                // the release's file list (fresh, not the 6 h cache)
                string body = null;
                string err = null;
                UnityWebRequest req = UnityWebRequest.Get(UpdateCore.ReleasesUrl(dir, repo));
                req.SetRequestHeader("User-Agent", "VNyan-plugin-update-check");
                req.SetRequestHeader("Accept", "application/vnd.github+json");
                req.timeout = 20;
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                    err = "could not reach GitHub" + (req.responseCode > 0 ? " (HTTP " + req.responseCode + ")" : "");
                else body = req.downloadHandler.text;
                req.Dispose();
                if (err != null) { Fail(err); yield break; }

                List<UpdateAsset> assets = UpdateCore.ZipAssets(body, tag, own.Length > 0 ? own : asmName);
                if (assets.Count == 0) { Fail("the release has no zip file"); yield break; }

                string lastErr = "none of the zip files matches this plugin";
                string goodZip = null, goodSha = null, goodFolders = null;
                long goodSize = 0;
                for (int a = 0; a < assets.Count && a < 4 && goodZip == null; a++)
                {
                    stepErr = null;
                    yield return host.StartCoroutine(Download(assets[a]));
                    if (stepErr != null) { lastErr = stepErr; continue; }
                    string zipPath = stepPath, zipSha = stepSha;
                    long zipSize = stepSize;
                    stepErr = null;
                    yield return host.StartCoroutine(VerifyZip(zipPath));
                    if (stepErr != null) { lastErr = stepErr; continue; }
                    goodZip = zipPath; goodSha = zipSha; goodSize = zipSize; goodFolders = stepFolders;
                }
                if (goodZip == null) { Fail(lastErr); yield break; }

                try
                {
                    UpdateCore.QueueJob(dir, repo, tag, current, goodZip, goodSize, goodSha, vnyan, own, goodFolders);
                    StartApplyHelper();
                    Say("update " + tag + " downloaded and checked (" + goodSize + " bytes, folders " + goodFolders + "); it installs when VNyan closes.");
                }
                catch (Exception e) { err = "could not queue the update (" + e.Message + ")"; }
                if (err != null) { Fail(err); yield break; }
                busy = false;
                ShowReady();
            }

            IEnumerator Download(UpdateAsset asset)
            {
                stepErr = null; stepPath = null; stepSha = null; stepSize = 0;
                string part = null, final = null;
                try
                {
                    if (!UpdateCore.UrlAllowed(asset.Url, dev)) stepErr = "the download address is not on GitHub";
                    else
                    {
                        string dl = Path.Combine(dir, "downloads");
                        Directory.CreateDirectory(dl);
                        final = Path.Combine(dl, key + "_" + UpdateCore.SafeFile(tag) + "_" + UpdateCore.SafeFile(asset.Name));
                        part = final + ".part";
                    }
                }
                catch (Exception e) { stepErr = "could not prepare the download folder (" + e.Message + ")"; }
                if (stepErr != null) yield break;

                UnityWebRequest req = new UnityWebRequest(asset.Url, UnityWebRequest.kHttpVerbGET);
                DownloadHandlerFile handler = new DownloadHandlerFile(part);
                handler.removeFileOnAbort = true;
                req.downloadHandler = handler;
                req.SetRequestHeader("User-Agent", "VNyan-plugin-update-check");
                req.redirectLimit = 10;
                AsyncOperation op = req.SendWebRequest();
                float lastMove = Time.realtimeSinceStartup;
                ulong lastBytes = 0;
                bool stalled = false;
                int lastPct = -1;
                while (!op.isDone)
                {
                    ulong b = req.downloadedBytes;
                    float now = Time.realtimeSinceStartup;
                    if (b != lastBytes) { lastBytes = b; lastMove = now; }
                    else if (!stalled && now - lastMove > 40f) { stalled = true; req.Abort(); }
                    int pct = asset.Size > 0 ? (int)Mathf.Min(100f, 100f * b / asset.Size) : Mathf.RoundToInt(req.downloadProgress * 100f);
                    if (pct != lastPct) { lastPct = pct; SetBadge("Downloading " + pct + "%", 112f, UpdBg, 0); }
                    yield return null;
                }
                bool ok = req.result == UnityWebRequest.Result.Success;
                long code = req.responseCode;
                req.Dispose();
                if (stalled) { stepErr = "the download stopped"; yield break; }
                if (!ok) { stepErr = "the download failed" + (code > 0 ? " (HTTP " + code + ")" : ""); yield break; }

                SetBadge("Checking download", 120f, UpdBg, 0);
                yield return null;   // let the new text draw before hashing
                try
                {
                    long len = new FileInfo(part).Length;
                    if (asset.Size > 0 && len != asset.Size) stepErr = "the download has the wrong size";
                    else
                    {
                        string sha = UpdateCore.Sha256Hex(part);
                        string want = UpdateCore.DigestHex(asset);
                        if (want.Length > 0 && want != sha) stepErr = "the download does not match GitHub's checksum";
                        else
                        {
                            File.Copy(part, final, true);
                            File.Delete(part);
                            stepPath = final; stepSha = sha; stepSize = len;
                        }
                    }
                }
                catch (Exception e) { stepErr = "could not check the download (" + e.Message + ")"; }
            }

            IEnumerator VerifyZip(string zip)
            {
                stepErr = null; stepFolders = "";
                string outFile = Path.Combine(dir, "verify_" + Guid.NewGuid().ToString("N") + ".txt");
                System.Diagnostics.Process p = null;
                try { p = UpdateCore.StartVerify(dir, zip, own, outFile); }
                catch (Exception e) { Say("verify helper: " + e.Message); }
                if (p == null) { stepErr = "could not start the update helper"; yield break; }
                float t0 = Time.realtimeSinceStartup;
                bool timedOut = false;
                while (true)
                {
                    bool done = true;
                    try { done = p.HasExited; } catch { }
                    if (done) break;
                    if (Time.realtimeSinceStartup - t0 > 90f) { timedOut = true; break; }
                    yield return new WaitForSecondsRealtime(0.2f);
                }
                if (timedOut)
                {
                    try { p.Kill(); } catch { }
                    stepErr = "the check took too long";
                    yield break;
                }
                string folders;
                stepErr = UpdateCore.ReadVerify(outFile, out folders);
                stepFolders = folders;
                try { if (File.Exists(outFile)) File.Delete(outFile); } catch { }
            }
        }

        static Text MakeLabel(RectTransform parent, string s, Font font, int size, FontStyle style,
                              float x, float y, float w, float h, Color color)
        {
            Text t = MakeText(parent, s, font, size, style);
            t.color = color;
            t.alignment = TextAnchor.UpperLeft;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            RectTransform r = t.rectTransform;
            r.anchorMin = new Vector2(0f, 1f);
            r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 1f);
            r.sizeDelta = new Vector2(w, h);
            r.anchoredPosition = new Vector2(x, y);
            return t;
        }

        static void MakeButton(RectTransform parent, string label, Font font, float x, float y, float w, float h,
                               Color color, UnityAction onClick)
        {
            GameObject go = new GameObject("Btn_" + label.Replace(" ", "").Replace("'", ""), typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            RectTransform r = go.GetComponent<RectTransform>();
            r.SetParent(parent, false);
            r.anchorMin = new Vector2(0f, 1f);
            r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 1f);
            r.sizeDelta = new Vector2(w, h);
            r.anchoredPosition = new Vector2(x, y);
            Image img = go.GetComponent<Image>();
            img.color = color;
            Button b = go.AddComponent<Button>();
            b.targetGraphic = img;
            ColorBlock cb = b.colors;
            cb.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f);
            cb.colorMultiplier = 1.3f;
            b.colors = cb;
            Text t = MakeText(go.transform, label, font, 11, FontStyle.Bold);
            t.color = Color.white;
            b.onClick.AddListener(onClick);
        }

        static Text MakeText(Transform parent, string s, Font font, int size, FontStyle style)
        {
            GameObject go = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            Text t = go.GetComponent<Text>();
            t.text = s;
            t.font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = size;
            t.fontStyle = style;
            t.alignment = TextAnchor.MiddleCenter;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }
        // ------------------------------------------------------------------ back up / restore

        const string BackupBtnName = "Btn_Backup";
        const string RestoreBtnName = "Btn_Restore";
        const string BackupHostName = "Backup_Host";
        const string RestorePopupName = "Panel_RestorePopup";
        const string BackupNoteName = "Label_BackupNote";

        /// <summary>
        /// Adds a small "Back up" and "Restore" button to the bottom row of <paramref name="window"/>
        /// (call it after HideOtherClose, so the freed row is the one that is shared). Back up copies
        /// <paramref name="configPaths"/> (files or folders) into
        /// ...\VNyan\PluginBackups\&lt;pluginName&gt;\&lt;date time&gt;\ and keeps the newest 20. Restore lists the
        /// newest 10 and stages the chosen one; it is put in place at the next start by
        /// <see cref="ApplyPendingRestore"/>. <paramref name="saveNow"/> (may be null) runs first so the
        /// backup has the current state. Safe to call more than once; never throws.
        /// </summary>
        public static void AddBackupButtons(GameObject window, string pluginName, string[] configPaths, Action saveNow)
        {
            try
            {
                if (window == null || string.IsNullOrEmpty(pluginName)) return;
                RectTransform wrt = window.GetComponent<RectTransform>();
                if (wrt == null) return;
                Transform have = wrt.Find(BackupHostName);
                BackupUi ui = have != null ? have.GetComponent<BackupUi>() : null;
                if (ui != null) { ui.Setup(wrt, pluginName, configPaths, saveNow); return; }
                GameObject host = new GameObject(BackupHostName, typeof(RectTransform));
                host.GetComponent<RectTransform>().SetParent(wrt, false);
                ui = host.AddComponent<BackupUi>();
                ui.Setup(wrt, pluginName, configPaths, saveNow);
                ui.BuildButtons();
            }
            catch (Exception e) { Debug.Log("[" + pluginName + "] backup buttons not added: " + e.Message); }
        }

        /// <summary>
        /// Call at the start of the plugin, BEFORE it reads its config. When the user chose a backup with
        /// Restore, copies its files over <paramref name="configPaths"/> and logs
        /// "[plugin] restored backup name". Never throws.
        /// </summary>
        public static void ApplyPendingRestore(string pluginName, string[] configPaths)
        {
            try
            {
                if (string.IsNullOrEmpty(pluginName)) return;
                string tag = "[" + pluginName + "] ";
                string root = PluginBackup.RootFor(Application.persistentDataPath, pluginName);
                string name = PluginBackup.ApplyPending(root, configPaths, delegate (string s) { Debug.Log(tag + s); });
                if (name != null) Debug.Log(tag + "restored backup " + name);
            }
            catch (Exception e) { try { Debug.Log("[" + pluginName + "] restore failed: " + e.Message); } catch { } }
        }

        internal sealed class BackupUi : MonoBehaviour
        {
            RectTransform window;
            string plugin = "", root = "";
            string[] paths = new string[0];
            Action saveNow;
            Font font = null;   // null: the built-in font
            GameObject popup;
            RectTransform noteRt;
            Text noteText;
            float noteUntil;
            float rowTop;
            bool warned;

            sealed class Job
            {
                public volatile bool done;
                public string name, error;
                public int kind;   // 1 = back up, 2 = restore
            }
            Job job;

            public void Setup(RectTransform win, string pluginName, string[] configPaths, Action save)
            {
                window = win;
                plugin = pluginName;
                paths = configPaths != null ? (string[])configPaths.Clone() : new string[0];
                saveNow = save;
                root = PluginBackup.RootFor(Application.persistentDataPath, pluginName);
            }

            void Say(string s) { Debug.Log("[" + plugin + "] " + s); }

            // ---- the two buttons in the bottom row

            public void BuildButtons()
            {
                const float gapToRow = 6f, pair = 4f;
                float L, R, top, bottom;
                List<RectTransform> row = BottomRow(window, out L, out R, out top, out bottom);
                float span = R - L;
                float bw = 58f;
                if (row.Count > 0 && span < 260f) bw = Mathf.Max(40f, (span * 0.45f - gapToRow - pair) * 0.5f);
                float reserve = gapToRow + 2f * bw + pair;
                float h = Mathf.Clamp(top - bottom, 20f, 34f);

                if (row.Count > 0)
                {
                    float k = (span - reserve) / span;
                    float sx = window.lossyScale.x / Mathf.Max(0.0001f, row[0].parent.lossyScale.x);
                    foreach (RectTransform b in row)
                    {
                        Vector3[] c = new Vector3[4];
                        b.GetWorldCorners(c);
                        float l = window.InverseTransformPoint(c[0]).x, r = window.InverseTransformPoint(c[2]).x;
                        float nl = L + (l - L) * k, nr = L + (r - L) * k;
                        b.offsetMin = new Vector2(b.offsetMin.x + (nl - l) * sx, b.offsetMin.y);
                        b.offsetMax = new Vector2(b.offsetMax.x + (nr - r) * sx, b.offsetMax.y);
                    }
                }
                else
                {
                    R = window.rect.xMax - 10f;
                    bottom = window.rect.yMin + 6f;
                    top = bottom + h;
                }
                rowTop = bottom + h;
                PlaceButton("Back up", R - bw - pair - bw, R - bw - pair, bottom, h, delegate { OnBackup(); });
                PlaceButton("Restore", R - bw, R, bottom, h, delegate { OnRestore(); });
            }

            // bottom-right anchored, so the buttons stay in the corner whatever the window does
            void PlaceButton(string label, float left, float right, float bottom, float h, UnityAction onClick)
            {
                MakeButton(window, label, font, 0f, 0f, right - left, h, GreyBtn, onClick);
                RectTransform r = (RectTransform)window.GetChild(window.childCount - 1);
                r.anchorMin = new Vector2(1f, 0f);
                r.anchorMax = new Vector2(1f, 0f);
                r.pivot = new Vector2(1f, 0f);
                r.anchoredPosition = new Vector2(right - window.rect.xMax, bottom - window.rect.yMin);
                r.SetAsLastSibling();
            }

            static bool Shown(RectTransform t, RectTransform window)
            {
                for (Transform p = t; p != null && p != window; p = p.parent)
                    if (!p.gameObject.activeSelf || p.name == PopupName || p.name == RestorePopupName) return false;
                return true;
            }

            // the lowest row of ordinary buttons (list buttons inside scroll areas and our own are skipped)
            List<RectTransform> BottomRow(RectTransform win, out float L, out float R, out float top, out float bottom)
            {
                var found = new List<RectTransform>();
                var lows = new List<float>();
                var highs = new List<float>();
                var lefts = new List<float>();
                var rights = new List<float>();
                float lowest = float.MaxValue;
                foreach (Button b in win.GetComponentsInChildren<Button>(true))
                {
                    RectTransform rt = b.transform as RectTransform;
                    if (rt == null || rt.name == CloseXName || rt.name == UpdateName || rt.name.StartsWith("Btn_")) continue;
                    if (!Shown(rt, win) || b.GetComponentInParent<ScrollRect>() != null) continue;
                    Vector3[] c = new Vector3[4];
                    rt.GetWorldCorners(c);
                    Vector3 a = win.InverseTransformPoint(c[0]), z = win.InverseTransformPoint(c[2]);
                    if (z.y - a.y < 14f || z.x - a.x < 20f) continue;
                    if (a.y > win.rect.yMin + win.rect.height * 0.3f) continue;
                    found.Add(rt); lows.Add(a.y); highs.Add(z.y); lefts.Add(a.x); rights.Add(z.x);
                    lowest = Mathf.Min(lowest, a.y);
                }
                var row = new List<RectTransform>();
                L = float.MaxValue; R = float.MinValue; top = float.MinValue; bottom = lowest;
                for (int i = 0; i < found.Count; i++)
                {
                    if (lows[i] > lowest + 3f) continue;
                    row.Add(found[i]);
                    L = Mathf.Min(L, lefts[i]); R = Mathf.Max(R, rights[i]); top = Mathf.Max(top, highs[i]);
                }
                if (row.Count == 0) { L = R = top = bottom = 0f; }
                return row;
            }

            // ---- clicks

            void OnBackup()
            {
                try
                {
                    if (job != null) return;
                    Call(saveNow);
                    Job j = new Job(); j.kind = 1; job = j;
                    string r = root; string[] p = paths;
                    System.Threading.ThreadPool.QueueUserWorkItem(delegate (object o)
                    {
                        try { j.name = PluginBackup.Backup(r, p, ""); }
                        catch (Exception e) { j.error = e.Message; }
                        j.done = true;
                    });
                }
                catch (Exception e) { job = null; Say("backup: " + e.Message); ShowNote("Backup failed."); }
            }

            void OnRestore()
            {
                try
                {
                    if (popup != null) { ClosePopup(); return; }
                    if (job != null) return;
                    OpenList();
                }
                catch (Exception e) { Say("restore list: " + e.Message); }
            }

            void Call(Action a) { if (a == null) return; try { a(); } catch (Exception e) { Say("save before backup: " + e.Message); } }

            void DoRestore(string name)
            {
                try
                {
                    if (job != null) return;
                    Call(saveNow);
                    Job j = new Job(); j.kind = 2; j.name = name; job = j;
                    string r = root; string[] p = paths;
                    System.Threading.ThreadPool.QueueUserWorkItem(delegate (object o)
                    {
                        try
                        {
                            PluginBackup.Backup(r, p, " before restore", name);
                            PluginBackup.Stage(r, name, p);
                        }
                        catch (Exception e) { j.error = e.Message; }
                        j.done = true;
                    });
                    OpenMessage("Working...", false);
                }
                catch (Exception e) { job = null; Say("restore: " + e.Message); OpenMessage("Could not restore: " + e.Message, true); }
            }

            void Update()
            {
                try
                {
                    if (job != null && job.done) Finish();
                    if (noteUntil > 0f && Time.unscaledTime > noteUntil)
                    {
                        noteUntil = 0f;
                        if (noteRt != null) noteRt.gameObject.SetActive(false);
                    }
                }
                catch (Exception e)
                {
                    job = null;
                    if (!warned) { warned = true; Say("backup update: " + e.Message); }
                }
            }

            void Finish()
            {
                Job j = job; job = null;
                if (j.kind == 1)
                {
                    if (j.error != null) { Say("backup failed: " + j.error); ShowNote("Backup failed. See the log."); }
                    else if (j.name == null) ShowNote("Nothing to back up yet.");
                    else
                    {
                        Say("saved backup " + j.name);
                        ShowNote("Saved a backup (" + DateTime.Now.ToString("h:mm tt", CultureInfo.InvariantCulture) + ")");
                    }
                }
                else
                {
                    if (j.error != null) { Say("restore failed: " + j.error); OpenMessage("Could not restore: " + j.error, true); }
                    else
                    {
                        Say("restore staged: " + j.name);
                        OpenMessage("This setup loads the next time VNyan starts. Restart VNyan to use it.", false);
                    }
                }
            }

            // ---- the short note above the buttons

            void ShowNote(string text)
            {
                if (window == null) return;
                if (noteRt == null)
                {
                    Transform old = window.Find(BackupNoteName);
                    if (old != null) UnityEngine.Object.Destroy(old.gameObject);
                    GameObject go = new GameObject(BackupNoteName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                    noteRt = go.GetComponent<RectTransform>();
                    noteRt.SetParent(window, false);
                    go.GetComponent<Image>().color = new Color(0.08f, 0.10f, 0.11f, 0.96f);
                    go.GetComponent<Image>().raycastTarget = false;
                    noteText = MakeText(noteRt, "", font, 11, FontStyle.Normal);
                    noteText.color = new Color(0.88f, 0.96f, 0.90f, 1f);
                }
                noteText.text = text;
                float w = Mathf.Min(window.rect.width - 16f, text.Length * 6.4f + 18f);
                noteRt.anchorMin = new Vector2(1f, 0f);
                noteRt.anchorMax = new Vector2(1f, 0f);
                noteRt.pivot = new Vector2(1f, 0f);
                noteRt.sizeDelta = new Vector2(w, 20f);
                noteRt.anchoredPosition = new Vector2(-10f, rowTop + 5f - window.rect.yMin);
                noteRt.gameObject.SetActive(true);
                noteRt.SetAsLastSibling();
                noteUntil = Time.unscaledTime + 7f;
            }

            // ---- the popup

            void ClosePopup()
            {
                if (popup != null) UnityEngine.Object.Destroy(popup);
                popup = null;
            }

            RectTransform NewPopup(float h, string title)
            {
                ClosePopup();
                Transform old = window.Find(RestorePopupName);
                if (old != null) UnityEngine.Object.Destroy(old.gameObject);
                float W = Mathf.Min(300f, window.rect.width - 2f * XInset);
                GameObject go = new GameObject(RestorePopupName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                RectTransform rt = go.GetComponent<RectTransform>();
                rt.SetParent(window, false);
                rt.anchorMin = new Vector2(1f, 1f);
                rt.anchorMax = new Vector2(1f, 1f);
                rt.pivot = new Vector2(1f, 1f);
                rt.sizeDelta = new Vector2(W, h);
                rt.anchoredPosition = new Vector2(-XInset, -(XTop + XHeight + 6f));
                go.GetComponent<Image>().color = PopBg;
                MakeLabel(rt, title, font, 12, FontStyle.Bold, 12f, -12f, W - 50f, 18f, Color.white);

                // the same light X as the update popup
                GameObject xo = new GameObject("X", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                RectTransform xr = xo.GetComponent<RectTransform>();
                xr.SetParent(rt, false);
                xr.anchorMin = new Vector2(1f, 1f);
                xr.anchorMax = new Vector2(1f, 1f);
                xr.pivot = new Vector2(1f, 1f);
                xr.sizeDelta = new Vector2(22f, 18f);
                xr.anchoredPosition = new Vector2(-8f, -8f);
                Image xi = xo.GetComponent<Image>();
                xi.color = Color.white;
                Sprite skin = UiSprite();
                if (skin != null) { xi.sprite = skin; xi.type = Image.Type.Sliced; }
                Button xb = xo.AddComponent<Button>();
                xb.targetGraphic = xi;
                xb.colors = ColorBlock.defaultColorBlock;
                Text xt = MakeText(xo.transform, "X", font, 11, FontStyle.Normal);
                xt.color = XInk;
                xb.onClick.AddListener(delegate { try { ClosePopup(); } catch (Exception e) { Say("restore popup: " + e.Message); } });
                popup = go;
                rt.SetAsLastSibling();
                return rt;
            }

            void OpenMessage(string text, bool isError)
            {
                float W = Mathf.Min(300f, window.rect.width - 2f * XInset);
                RectTransform rt = NewPopup(12f + 18f + 6f + 62f + 6f + 26f + 12f, "Restore a setup");
                MakeLabel(rt, text, font, 11, FontStyle.Normal, 12f, -36f, W - 24f, 62f,
                          isError ? new Color(1f, 0.80f, 0.74f, 1f) : new Color(0.88f, 0.96f, 0.90f, 1f));
                MakeButton(rt, "OK", font, 12f, -(36f + 62f + 6f), W - 24f, 26f, GreyBtn, delegate
                {
                    try { ClosePopup(); } catch (Exception e) { Say("restore popup: " + e.Message); }
                });
            }

            void OpenList()
            {
                List<BackupInfo> list = PluginBackup.List(root, PluginBackup.ListCount);
                float W = Mathf.Min(300f, window.rect.width - 2f * XInset);
                float iw = W - 24f;
                int maxRows = Mathf.Max(1, (int)((window.rect.height - 170f) / 26f));
                int n = Mathf.Min(list.Count, maxRows);
                float body = n == 0 ? 40f : n * 26f;
                RectTransform rt = NewPopup(12f + 18f + 6f + 44f + 4f + body + 12f, "Restore a setup");
                MakeLabel(rt, "Pick a backup to go back to. It loads the next time VNyan starts. Your current setup is saved first.",
                          font, 11, FontStyle.Normal, 12f, -36f, iw, 44f, new Color(0.88f, 0.96f, 0.90f, 1f));
                float y = -(36f + 44f + 4f);
                if (n == 0)
                {
                    MakeLabel(rt, "No backups yet. Press Back up first.", font, 11, FontStyle.Normal, 12f, y, iw, 30f, Color.white);
                    return;
                }
                for (int i = 0; i < n; i++)
                {
                    BackupInfo bi = list[i];
                    string label = bi.Label;
                    MakeLabel(rt, label, font, 11, FontStyle.Normal, 12f, y - 3f, iw - 70f, 18f, Color.white);
                    string pick = bi.Name;
                    MakeButton(rt, "Restore", font, 12f + iw - 64f, y, 64f, 22f, UpdBg, delegate { DoRestore(pick); });
                    y -= 26f;
                }
            }
        }

    }

#region UpdateCore (plain .NET, no Unity types)
    /// <summary>One .zip file attached to a release.</summary>
    internal sealed class UpdateAsset
    {
        public string Name = "", Url = "", Digest = "";
        public long Size;
    }

    /// <summary>
    /// The parts of the one-click updater that do not touch Unity: release JSON, queue files,
    /// the helper script and how it is started. The unzipping and copying is done by the helper
    /// script (written next to the queue), so no plugin needs a zip reference.
    /// </summary>
    internal static class UpdateCore
    {
        public static Action<string> Log = delegate (string s) { };

        // ---- small file helpers

        public static string Q(string s) { return "\"" + s + "\""; }

        public static string SafeFile(string s)
        {
            if (string.IsNullOrEmpty(s)) return "x";
            return Regex.Replace(s, "[^A-Za-z0-9_.-]", "_");
        }

        public static string Sha256Hex(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (SHA256 h = SHA256.Create())
            {
                byte[] hash = h.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        public static Dictionary<string, string> ReadKv(string path)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string l in File.ReadAllLines(path, Encoding.UTF8))
            {
                int i = l.IndexOf('=');
                if (i > 0) d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
            }
            return d;
        }

        // ---- test hook: PluginUpdates\dev_api.txt holds another base URL for the GitHub API

        public static string DevBase(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir)) return null;
                string p = Path.Combine(dir, "dev_api.txt");
                if (!File.Exists(p)) return null;
                foreach (string l in File.ReadAllLines(p, Encoding.UTF8))
                {
                    string t = l.Trim().TrimEnd('/');
                    if (t.Length > 0) return t;
                }
            }
            catch { }
            return null;
        }

        public static string ReleasesUrl(string dir, string repo)
        {
            string b = DevBase(dir);
            return (b != null ? b : "https://api.github.com") + "/repos/" + repo + "/releases?per_page=20";
        }

        /// <summary>Downloads must come from GitHub over https (anything goes in the test hook).</summary>
        public static bool UrlAllowed(string url, bool dev)
        {
            if (string.IsNullOrEmpty(url)) return false;
            if (dev) return url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u) || u.Scheme != "https") return false;
            string h = u.Host.ToLowerInvariant();
            return h == "github.com" || h.EndsWith(".github.com") || h.EndsWith(".githubusercontent.com");
        }

        // ---- release JSON

        /// <summary>The .zip assets of the release with this tag; ones whose name contains <paramref name="hint"/> come first.</summary>
        public static List<UpdateAsset> ZipAssets(string json, string tag, string hint)
        {
            List<UpdateAsset> first = new List<UpdateAsset>(), rest = new List<UpdateAsset>();
            List<object> rels = MiniJson.Parse(json) as List<object>;
            if (rels == null) return first;
            foreach (object o in rels)
            {
                Dictionary<string, object> r = o as Dictionary<string, object>;
                if (r == null || MiniJson.Str(r, "tag_name") != tag || MiniJson.IsTrue(r, "draft")) continue;
                List<object> assets = MiniJson.Get(r, "assets") as List<object>;
                if (assets == null) break;
                foreach (object ao in assets)
                {
                    Dictionary<string, object> a = ao as Dictionary<string, object>;
                    if (a == null) continue;
                    UpdateAsset x = new UpdateAsset();
                    x.Name = MiniJson.Str(a, "name");
                    x.Url = MiniJson.Str(a, "browser_download_url");
                    x.Digest = MiniJson.Str(a, "digest");
                    object sz = MiniJson.Get(a, "size");
                    if (sz is double) x.Size = (long)(double)sz;
                    string state = MiniJson.Str(a, "state");
                    if (!x.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || x.Url.Length == 0) continue;
                    if (state.Length > 0 && state != "uploaded") continue;
                    if (!string.IsNullOrEmpty(hint) && x.Name.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0) first.Add(x);
                    else rest.Add(x);
                }
                break;
            }
            first.AddRange(rest);
            return first;
        }

        /// <summary>Empty string when the asset has no usable sha256 digest.</summary>
        public static string DigestHex(UpdateAsset a)
        {
            if (a == null || a.Digest == null) return "";
            string d = a.Digest.Trim();
            if (!d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) return "";
            return d.Substring(7).Trim().ToLowerInvariant();
        }

        // ---- the helper script

        public const string ScriptName = "updater.ps1";

        public static int ScriptVersionOf(string text)
        {
            if (text == null) return 0;
            Match m = Regex.Match(text, "^\\s*#\\s*updater-version\\s+(\\d+)");
            int v;
            return m.Success && int.TryParse(m.Groups[1].Value, out v) ? v : 0;
        }

        /// <summary>Writes updater.ps1 (UTF-8 with BOM) unless a copy of the same or a newer version is already there.</summary>
        public static string EnsureScript(string dir)
        {
            string path = Path.Combine(dir, ScriptName);
            string text = ScriptSource.Replace("\r\n", "\n").Replace("\n", "\r\n");
            try
            {
                Directory.CreateDirectory(dir);
                if (File.Exists(path))
                {
                    string cur = File.ReadAllText(path, Encoding.UTF8);
                    if (ScriptVersionOf(cur) > ScriptVersionOf(text) || cur == text) return path;
                }
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, text, new UTF8Encoding(true));
                File.Copy(tmp, path, true);
                File.Delete(tmp);
            }
            catch (Exception e)
            {
                Log("could not write the update helper: " + e.Message);
                if (!File.Exists(path)) return null;
            }
            return path;
        }

        /// <summary>Starts the helper script hidden. Returns null when it could not be started.</summary>
        public static System.Diagnostics.Process RunScript(string dir, string args)
        {
            string script = EnsureScript(dir);
            if (script == null) return null;
            string root = Environment.GetEnvironmentVariable("SystemRoot");
            if (string.IsNullOrEmpty(root)) root = "C:\\Windows";
            string ps = Path.Combine(root, "System32\\WindowsPowerShell\\v1.0\\powershell.exe");
            if (!File.Exists(ps)) ps = "powershell.exe";
            System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(ps,
                "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File " + Q(script) + " " + args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden;
            return System.Diagnostics.Process.Start(psi);
        }

        /// <summary>Starts the Verify run; the answer lands in <paramref name="outFile"/>.</summary>
        public static System.Diagnostics.Process StartVerify(string dir, string zip, string want, string outFile)
        {
            string a = "-Mode Verify -Dir " + Q(dir) + " -Zip " + Q(zip) + " -OutFile " + Q(outFile);
            if (!string.IsNullOrEmpty(want)) a += " -Want " + Q(want);
            return RunScript(dir, a);
        }

        /// <summary>Reads the Verify answer. Returns null when the zip is fine (folders filled in), else the reason.</summary>
        public static string ReadVerify(string outFile, out string folders)
        {
            folders = "";
            if (!File.Exists(outFile)) return "the update helper did not answer";
            Dictionary<string, string> kv = ReadKv(outFile);
            string ok, reason;
            kv.TryGetValue("ok", out ok);
            if (ok == "1")
            {
                kv.TryGetValue("folders", out folders);
                if (folders == null) folders = "";
                return null;
            }
            kv.TryGetValue("reason", out reason);
            return string.IsNullOrEmpty(reason) ? "the download is not a usable plugin zip" : reason;
        }

        /// <summary>Starts the helper that waits for <paramref name="pid"/> to exit and then installs every queued job.</summary>
        public static System.Diagnostics.Process StartApply(string dir, int pid, long startTicks)
        {
            // The hash of the script file as written just now: the helper hands it on to the
            // administrator run, which refuses to start if the file is not byte for byte this one.
            string script = EnsureScript(dir);
            if (script == null) return null;
            string sha = Sha256Hex(script);
            return RunScript(dir, "-Mode Apply -Dir " + Q(dir) + " -WaitPid " + pid + " -WaitStart " + startTicks + " -ScriptSha " + sha);
        }

        // ---- the queue

        public static string JobPath(string dir, string repo, string tag)
        {
            return Path.Combine(Path.Combine(dir, "pending"), repo.Replace('/', '_') + "__" + SafeFile(tag) + ".job");
        }

        public static string QueueJob(string dir, string repo, string tag, string old, string zip, long size, string sha,
                                      string vnyan, string own, string folders)
        {
            string path = JobPath(dir, repo, tag);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string[] lines =
            {
                "repo=" + repo, "tag=" + tag, "old=" + old, "zip=" + zip, "size=" + size.ToString(CultureInfo.InvariantCulture),
                "sha=" + sha, "vnyan=" + vnyan, "plugin=" + (own ?? ""), "folders=" + folders,
                "queued=" + DateTime.UtcNow.ToString("o")
            };
            string tmp = path + ".tmp";
            File.WriteAllLines(tmp, lines, new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
            return path;
        }

        /// <summary>Sets a job file aside (never deletes it).</summary>
        public static void MoveJobAway(string dir, string jobFile, string suffix)
        {
            string dd = Path.Combine(Path.Combine(dir, "pending"), "done");
            Directory.CreateDirectory(dd);
            File.Move(jobFile, Path.Combine(dd, Path.GetFileName(jobFile) + "." + DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "." + suffix));
        }

        // ---- which Items\Assemblies folder this plugin lives in

        public static string FindOwnFolder(System.Reflection.Assembly asm, string vnyan)
        {
            try
            {
                string loc = asm.Location;
                if (!string.IsNullOrEmpty(loc))
                {
                    string d = Path.GetDirectoryName(loc);
                    string up = d != null ? Path.GetFileName(Path.GetDirectoryName(d)) : null;
                    if (up != null && up.Equals("Assemblies", StringComparison.OrdinalIgnoreCase)) return Path.GetFileName(d);
                }
            }
            catch { }
            try
            {
                string dll = asm.GetName().Name + ".dll";
                string root = Path.Combine(vnyan, "Items\\Assemblies");
                if (Directory.Exists(root))
                    foreach (string d in Directory.GetDirectories(root))
                        if (File.Exists(Path.Combine(d, dll))) return Path.GetFileName(d);
            }
            catch { }
            return "";
        }

        // ---- a small JSON reader (objects, arrays, strings, numbers, true/false/null)

        internal static class MiniJson
        {
            public static object Parse(string s)
            {
                if (string.IsNullOrEmpty(s)) return null;
                try { int i = 0; return Value(s, ref i); } catch { return null; }
            }

            public static object Get(Dictionary<string, object> d, string k)
            {
                object v;
                return d.TryGetValue(k, out v) ? v : null;
            }

            public static string Str(Dictionary<string, object> d, string k)
            {
                string s = Get(d, k) as string;
                return s ?? "";
            }

            public static bool IsTrue(Dictionary<string, object> d, string k)
            {
                object v = Get(d, k);
                return v is bool && (bool)v;
            }

            static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

            static object Value(string s, ref int i)
            {
                Ws(s, ref i);
                char c = s[i];
                if (c == '{')
                {
                    i++;
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    Ws(s, ref i);
                    if (s[i] == '}') { i++; return d; }
                    while (true)
                    {
                        Ws(s, ref i);
                        string k = Text(s, ref i);
                        Ws(s, ref i);
                        if (s[i] != ':') throw new FormatException();
                        i++;
                        d[k] = Value(s, ref i);
                        Ws(s, ref i);
                        if (s[i] == ',') { i++; continue; }
                        if (s[i] == '}') { i++; return d; }
                        throw new FormatException();
                    }
                }
                if (c == '[')
                {
                    i++;
                    List<object> l = new List<object>();
                    Ws(s, ref i);
                    if (s[i] == ']') { i++; return l; }
                    while (true)
                    {
                        l.Add(Value(s, ref i));
                        Ws(s, ref i);
                        if (s[i] == ',') { i++; continue; }
                        if (s[i] == ']') { i++; return l; }
                        throw new FormatException();
                    }
                }
                if (c == '"') return Text(s, ref i);
                if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
                if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
                if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
                int st = i;
                while (i < s.Length && "+-.eE0123456789".IndexOf(s[i]) >= 0) i++;
                if (i == st) throw new FormatException();
                return double.Parse(s.Substring(st, i - st), CultureInfo.InvariantCulture);
            }

            static string Text(string s, ref int i)
            {
                if (s[i] != '"') throw new FormatException();
                i++;
                StringBuilder sb = new StringBuilder();
                while (true)
                {
                    char c = s[i++];
                    if (c == '"') break;
                    if (c != '\\') { sb.Append(c); continue; }
                    char e = s[i++];
                    switch (e)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'u':
                            sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            i += 4;
                            break;
                        default: sb.Append(e); break;
                    }
                }
                return sb.ToString();
            }
        }

        // The helper script (see src\updater.ps1). Everything that unzips or copies lives there.
        public const string ScriptSource = @"# updater-version 2
# Installs plugin updates that the plugins queued while VNyan was running.
#   -Mode Verify : open a downloaded zip and say which plugin folders it holds (-Zip, -Want, -OutFile)
#   -Mode Apply  : wait for VNyan to close, then copy every queued update in (-Dir, -WaitPid)
# When the plugin folder is write-protected, Apply starts a second copy of this script with
# administrator rights (-Elevated). That copy trusts nothing in the PluginUpdates folder: it
# re-reads the release from api.github.com and only installs a zip whose SHA-256 is the digest
# GitHub lists for it.
# Keep this file ASCII. It is saved with a UTF-8 BOM.
param(
    [string]$Mode = 'Apply',
    [string]$Dir = '',
    [string]$Zip = '',
    [string]$Want = '',
    [string]$OutFile = '',
    [int]$WaitPid = 0,
    [long]$WaitStart = 0,
    [string]$ScriptSha = '',
    [string]$Outbox = '',
    [switch]$Elevated,
    [switch]$NoElevate,
    [string]$TestApiBase = '',
    [switch]$TestElevate
)
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$isAdmin = $false
try { $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) } catch { }
# Test switches only work in a process that has no administrator rights to protect.
$apiBase = 'https://api.github.com'
if (-not $isAdmin -and $TestApiBase -ne '') { $apiBase = $TestApiBase.TrimEnd('/') }
$logFile = $null
if ($Elevated) {
    if ($Mode -eq 'Apply' -and $Outbox -ne '') { [void][IO.Directory]::CreateDirectory($Outbox); $logFile = Join-Path $Outbox 'elevated.log' }
} elseif ($Dir -ne '') { $logFile = Join-Path $Dir 'updater.log' }

function Log([string]$m) {
    if (-not $logFile) { return }
    try {
        $who = 'user'
        if ($Elevated) { $who = 'admin' }
        $line = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + ' [' + $Mode + ' ' + $who + ' ' + $PID + '] ' + $m + [Environment]::NewLine
        [IO.File]::AppendAllText($logFile, $line, $utf8)
    } catch { }
}

function Test-SafeName([string]$n) {
    if ($n.Length -eq 0 -or $n.Length -gt 120) { return $false }
    if ($n.Contains('..')) { return $false }
    return ($n -match '^[A-Za-z0-9][A-Za-z0-9 _.()+-]*\z')
}

function Safe-File([string]$s) { return [regex]::Replace($s, '[^A-Za-z0-9_.-]', '_') }

function Get-Sha([string]$path) {
    $s = [IO.File]::OpenRead($path)
    try {
        $h = [Security.Cryptography.SHA256]::Create()
        return ([BitConverter]::ToString($h.ComputeHash($s))).Replace('-', '').ToLower()
    } finally { $s.Dispose() }
}

function Read-Kv([string]$path) {
    $h = @{}
    foreach ($l in [IO.File]::ReadAllLines($path, $utf8)) {
        $i = $l.IndexOf('=')
        if ($i -gt 0) { $h[$l.Substring(0, $i).Trim()] = $l.Substring($i + 1).Trim() }
    }
    return $h
}

# Plugin folders in a zip: any folder (at any depth) that directly holds a .dll and a .vnobj.
function Inspect-Zip([string]$zipPath) {
    $res = @{ Ok = $false; Reason = ''; Folders = @() }
    try { Add-Type -AssemblyName System.IO.Compression.FileSystem } catch { }
    $z = $null
    try { $z = [IO.Compression.ZipFile]::OpenRead($zipPath) }
    catch { $res.Reason = 'the file is not a valid zip'; return $res }
    try {
        $dirs = @{}
        foreach ($e in $z.Entries) {
            $full = $e.FullName.Replace('\', '/')
            if ($full.EndsWith('/')) { continue }
            $parts = $full.Split('/')
            if ($parts.Length -lt 2) { continue }
            $file = $parts[$parts.Length - 1]
            if ($file -notmatch '\.(dll|vnobj)\z') { continue }
            $dirPath = [string]::Join('/', $parts, 0, $parts.Length - 1)
            if (-not $dirs.ContainsKey($dirPath)) { $dirs[$dirPath] = @{ Name = $parts[$parts.Length - 2]; Files = @{} } }
            $dirs[$dirPath].Files[$file] = $e.FullName
        }
        $found = @()
        $seen = @{}
        foreach ($k in ($dirs.Keys | Sort-Object)) {
            $d = $dirs[$k]
            $hasDll = $false
            $hasObj = $false
            foreach ($f in $d.Files.Keys) { if ($f -match '\.dll\z') { $hasDll = $true } else { $hasObj = $true } }
            if (-not ($hasDll -and $hasObj)) { continue }
            if (-not (Test-SafeName $d.Name)) { $res.Reason = 'a folder name in the zip is not allowed'; return $res }
            foreach ($f in $d.Files.Keys) {
                if (-not (Test-SafeName $f)) { $res.Reason = 'a file name in the zip is not allowed'; return $res }
            }
            if ($seen.ContainsKey($d.Name.ToLower())) { $res.Reason = 'the zip has two folders called ' + $d.Name; return $res }
            $seen[$d.Name.ToLower()] = $true
            $found += ,@{ Name = $d.Name; Files = $d.Files }
        }
        if ($found.Count -eq 0) { $res.Reason = 'the zip has no plugin folder with a .dll and a .vnobj'; return $res }
        $res.Folders = $found
        $res.Ok = $true
        return $res
    } finally { $z.Dispose() }
}

if ($Mode -eq 'Verify') {
    $lines = @()
    try {
        $r = Inspect-Zip $Zip
        if (-not $r.Ok) { $lines = @('ok=0', ('reason=' + $r.Reason)) }
        else {
            $names = @()
            foreach ($f in $r.Folders) { $names += $f.Name }
            if ($Want -ne '' -and ($names -notcontains $Want)) {
                $lines = @('ok=0', ('reason=the zip has no folder for this plugin (' + $Want + ')'))
            } else { $lines = @('ok=1', ('folders=' + ($names -join '|'))) }
        }
    } catch { $lines = @('ok=0', 'reason=the check failed'); Log ('verify error: ' + $_.Exception.Message) }
    [IO.File]::WriteAllLines($OutFile, $lines, $utf8)
    Log ('verify ' + $Zip + ' -> ' + ($lines -join ' / '))
    exit 0
}

if ($Mode -ne 'Apply' -or $Dir -eq '') { exit 2 }
if ($Elevated -and $Outbox -eq '') { exit 4 }

$pending = Join-Path $Dir 'pending'
# the hash of this very file as it was when the helper started (the plugin passes its own reading of the file)
$selfSha = $ScriptSha.ToLower()
if (-not $Elevated -and $selfSha -eq '') { try { $selfSha = Get-Sha $PSCommandPath } catch { } }

function Test-Writable([string]$d) {
    try {
        $p = Join-Path $d ('.updprobe-' + [Guid]::NewGuid().ToString('N'))
        $fs = [IO.File]::Create($p)
        $fs.Dispose()
        [IO.File]::Delete($p)
        return $true
    } catch { return $false }
}

function Get-Jobs {
    return @(Get-ChildItem -LiteralPath $pending -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -eq '.job' } | Sort-Object Name)
}

# Results go to PluginUpdates\results, except in the administrator run, which writes nothing
# into folders the user can change: it leaves them in its own protected folder for the first copy to pick up.
function Write-Result($job, [string]$status, [string]$msg, [int]$count) {
    try {
        $rd = Join-Path $Dir 'results'
        if ($Elevated) { $rd = $Outbox }
        [void][IO.Directory]::CreateDirectory($rd)
        $key = ([string]$job.repo).Replace('/', '_')
        $lines = @(('status=' + $status), ('repo=' + $job.repo), ('tag=' + $job.tag), ('old=' + $job.old),
                   ('files=' + $count), ('message=' + $msg), ('time=' + [DateTime]::UtcNow.ToString('o')))
        [IO.File]::WriteAllLines((Join-Path $rd ($key + '.txt')), $lines, $utf8)
    } catch { Log ('could not write the result: ' + $_.Exception.Message) }
}

function Move-JobAway($f, [string]$suffix) {
    if ($Elevated) { return }
    try {
        $dd = Join-Path $pending 'done'
        [void](New-Item -ItemType Directory -Force -Path $dd)
        $name = $f.Name + '.' + (Get-Date).ToString('yyyyMMddHHmmss') + '.' + $suffix
        Move-Item -LiteralPath $f.FullName -Destination (Join-Path $dd $name) -Force
    } catch { Log ('could not move the job file: ' + $_.Exception.Message) }
}

function Copy-Retry([string]$src, [string]$dst) {
    $last = $null
    for ($i = 0; $i -lt 20; $i++) {
        try { [IO.File]::Copy($src, $dst, $true); return } catch { $last = $_; Start-Sleep -Milliseconds 1500 }
    }
    throw $last
}

# Replace $dst with $src without ever leaving half a file: copy beside it, then swap.
function Put-File([string]$src, [string]$dst) {
    $tmp = $dst + '.updnew'
    [IO.File]::Copy($src, $tmp, $true)
    $last = $null
    for ($i = 0; $i -lt 20; $i++) {
        try {
            if ([IO.File]::Exists($dst)) { [IO.File]::Replace($tmp, $dst, [NullString]::Value) } else { [IO.File]::Move($tmp, $dst) }
            return
        } catch { $last = $_; Start-Sleep -Milliseconds 1500 }
    }
    throw $last
}

function Wait-VNyanGone([string]$vn) {
    $full = ''
    try { $full = [IO.Path]::GetFullPath($vn).TrimEnd('\') + '\' } catch { return }
    $waited = 0
    while ($true) {
        $running = $false
        foreach ($p in @(Get-Process -Name 'VNyan' -ErrorAction SilentlyContinue)) {
            $path = ''
            try { $path = $p.Path } catch { }
            if ($path -and $path.StartsWith($full, [StringComparison]::OrdinalIgnoreCase)) { $running = $true }
        }
        if (-not $running) { return }
        if ($waited -eq 0) { Log 'VNyan is running again, waiting for it to close' }
        $waited++
        Start-Sleep -Seconds 2
    }
}

# ---- what GitHub says about a release (used by the administrator path) ----

function Get-Json([string]$url) {
    try { [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12 } catch { }
    $req = [Net.HttpWebRequest]::Create($url)
    $req.UserAgent = 'VNyan-plugin-updater'
    $req.Accept = 'application/vnd.github+json'
    $req.Timeout = 20000
    $req.ReadWriteTimeout = 20000
    $resp = $req.GetResponse()
    try {
        $sr = New-Object IO.StreamReader($resp.GetResponseStream(), [Text.Encoding]::UTF8)
        return $sr.ReadToEnd()
    } finally { $resp.Close() }
}

# The SHA-256 GitHub lists for the release asset that $zipName was downloaded from.
# Throws FAIL:... when the repo is not one of ours, the release or asset cannot be found,
# or the asset has no digest (then only install.bat from the release can be trusted).
function Get-ExpectedDigest($job, [string]$zipName) {
    $repo = [string]$job.repo
    $tag = [string]$job.tag
    if ($repo -notmatch '^alienware377/VNyan-[A-Za-z0-9._-]+\z') { throw 'FAIL:that repository is not allowed' }
    if ($tag -notmatch '^[A-Za-z0-9][A-Za-z0-9._+-]{0,40}\z') { throw 'FAIL:that release name is not allowed' }
    $rel = $null
    try { $rel = (Get-Json ($apiBase + '/repos/' + $repo + '/releases/tags/' + [Uri]::EscapeDataString($tag))) | ConvertFrom-Json }
    catch { Log ('release lookup failed: ' + $_.Exception.Message); throw 'FAIL:could not check the update with GitHub' }
    if ($rel -eq $null -or [string]$rel.tag_name -ne $tag) { throw 'FAIL:GitHub does not list that release' }
    $prefix = $repo.Replace('/', '_') + '_' + (Safe-File $tag) + '_'
    $asset = $null
    foreach ($a in @($rel.assets)) {
        $n = [string]$a.name
        if ($n -match '\.zip\z' -and (($prefix + (Safe-File $n)) -eq $zipName)) { $asset = $a }
    }
    if ($asset -eq $null) { throw 'FAIL:the zip is not a file of that release' }
    if ([string]$asset.digest -notmatch '^sha256:([0-9a-fA-F]{64})\z') { throw 'FAIL:Please run install.bat from the release' }
    return $Matches[1].ToLower()
}

function Assert-VNyanFolder([string]$vn) {
    $full = [IO.Path]::GetFullPath($vn).TrimEnd('\')
    if (-not ([IO.File]::Exists($full + '\VNyan.exe') -and [IO.Directory]::Exists($full + '\VNyan_Data') -and [IO.Directory]::Exists($full + '\Items\Assemblies'))) {
        throw 'FAIL:could not find the VNyan folder'
    }
}

function Get-Short([string]$msg) {
    if ($msg.StartsWith('FAIL:')) { return $msg.Substring(5) }
    if ($msg -match 'denied|not allowed|privilege') { return 'the VNyan plugin folder is write-protected' }
    if ($msg -match 'being used|in use|sharing') { return 'a plugin file is still in use' }
    return 'something went wrong, see updater.log'
}

function Process-Job($f) {
    $job = $null
    $stage = $null
    $stageRoot = $null
    $applied = @()
    $zcopy = $null
    try {
        $job = Read-Kv $f.FullName
        $need = @('repo', 'tag', 'zip', 'vnyan')
        if (-not $Elevated) { $need += @('size', 'sha') }
        foreach ($k in $need) {
            if (-not $job.ContainsKey($k) -or $job[$k] -eq '') { throw 'FAIL:the update job is incomplete' }
        }
        $old = ''
        if ($job.ContainsKey('old')) { $old = [string]$job.old }
        $label = ($old -replace '[^A-Za-z0-9_-]', '_')
        if ($label -eq '') { $label = 'old' }
        $vn = [string]$job.vnyan
        $assem = Join-Path $vn 'Items\Assemblies'
        if (-not (Test-Path -LiteralPath $assem)) { throw 'FAIL:could not find the VNyan plugin folder' }
        if ($Elevated) { Assert-VNyanFolder $vn }
        $assemFull = [IO.Path]::GetFullPath($assem).TrimEnd('\')
        Wait-VNyanGone $vn

        $zipFull = [IO.Path]::GetFullPath([string]$job.zip)
        $dl = [IO.Path]::GetFullPath((Join-Path $Dir 'downloads')).TrimEnd('\') + '\'
        if (-not $zipFull.StartsWith($dl, [StringComparison]::OrdinalIgnoreCase)) { throw 'FAIL:the download is not in the update folder' }
        if (-not [IO.File]::Exists($zipFull)) { throw 'FAIL:the downloaded file is missing' }

        $zipUse = $zipFull
        if ($Elevated) {
            # nothing from the PluginUpdates folder is believed: GitHub's digest decides, on a private copy
            $digest = Get-ExpectedDigest $job ([IO.Path]::GetFileName($zipFull))
            $work = $PSScriptRoot
            $zcopy = Join-Path $work ('job-' + [Guid]::NewGuid().ToString('N') + '.zip')
            [IO.File]::Copy($zipFull, $zcopy)
            if ((Get-Sha $zcopy) -ne $digest) { throw 'FAIL:the download does not match the checksum GitHub lists' }
            $zipUse = $zcopy
            $stageRoot = Join-Path $work 'staging'
        } else {
            if ((New-Object IO.FileInfo($zipFull)).Length -ne [long]$job.size) { throw 'FAIL:the downloaded file changed after it was checked' }
            if ((Get-Sha $zipFull) -ne ([string]$job.sha).ToLower()) { throw 'FAIL:the downloaded file changed after it was checked' }
            $stageRoot = Join-Path $Dir 'staging'
        }
        $r = Inspect-Zip $zipUse
        if (-not $r.Ok) { throw ('FAIL:' + $r.Reason) }

        # 1. unpack everything first, and hash it
        $key = ([string]$job.repo).Replace('/', '_')
        $stage = Join-Path $stageRoot ($key + '-' + (Get-Date).ToString('yyyyMMddHHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 6))
        [void][IO.Directory]::CreateDirectory($stage)
        $items = @()
        $z = [IO.Compression.ZipFile]::OpenRead($zipUse)
        try {
            foreach ($fo in $r.Folders) {
                $fd = Join-Path $stage $fo.Name
                [void][IO.Directory]::CreateDirectory($fd)
                foreach ($fn in $fo.Files.Keys) {
                    $entry = $z.GetEntry($fo.Files[$fn])
                    $target = Join-Path $fd $fn
                    $in = $entry.Open()
                    $out = [IO.File]::Create($target)
                    try { $in.CopyTo($out) } finally { $out.Dispose(); $in.Dispose() }
                    $items += ,@{ Folder = $fo.Name; File = $fn; Src = $target; Sha = (Get-Sha $target) }
                }
            }
        } finally { $z.Dispose() }

        # 2. copy, keeping a backup of every file that is replaced. Every target must resolve to
        #    <VNyan>\Items\Assemblies\<Name>\<file>, nothing above, below or beside that.
        foreach ($it in $items) {
            $tdir = [IO.Path]::GetFullPath((Join-Path $assem $it.Folder)).TrimEnd('\')
            if (-not ([IO.Path]::GetDirectoryName($tdir) -eq $assemFull)) { throw 'FAIL:a plugin folder name is not allowed' }
            $dst = [IO.Path]::GetFullPath((Join-Path $tdir $it.File))
            if (-not ([IO.Path]::GetDirectoryName($dst) -eq $tdir)) { throw 'FAIL:a plugin file name is not allowed' }
            if ([IO.Directory]::Exists($tdir)) {
                if (([IO.File]::GetAttributes($tdir) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'FAIL:a plugin folder is a link' }
            } else { [void][IO.Directory]::CreateDirectory($tdir) }
            $rec = @{ Dst = $dst; Bak = $null }
            if ([IO.File]::Exists($dst)) {
                if ((Get-Sha $dst) -ne $it.Sha) {
                    $bak = $dst + '.bak-' + $label
                    $n = 1
                    while ([IO.File]::Exists($bak)) { $n++; $bak = $dst + '.bak-' + $label + '-' + $n }
                    Copy-Retry $dst $bak
                    $rec.Bak = $bak
                }
            }
            $applied += ,$rec
            if ([IO.File]::Exists($dst) -and ((Get-Sha $dst) -eq $it.Sha)) { continue }
            Put-File $it.Src $dst
            if ((Get-Sha $dst) -ne $it.Sha) { throw 'FAIL:a copied file did not match the download' }
        }
        Write-Result $job 'ok' ('installed ' + $items.Count + ' files') $items.Count
        Log ('installed ' + $job.repo + ' ' + $job.tag + ' (' + $items.Count + ' files)')
        Move-JobAway $f 'ok'
    } catch {
        $msg = $_.Exception.Message
        $short = Get-Short $msg
        Log ('FAILED ' + $f.Name + ': ' + $msg)
        # put every replaced file back
        for ($i = $applied.Count - 1; $i -ge 0; $i--) {
            $a = $applied[$i]
            try { if ($a.Bak) { [IO.File]::Copy($a.Bak, $a.Dst, $true) } } catch { Log ('could not restore ' + $a.Dst + ': ' + $_.Exception.Message) }
            try { if ([IO.File]::Exists($a.Dst + '.updnew')) { [IO.File]::Delete($a.Dst + '.updnew') } } catch { }
        }
        if ($job -ne $null -and $job.ContainsKey('repo')) {
            $fake = @{ repo = $job.repo; tag = $job.tag; old = $job.old }
            Write-Result $fake 'fail' $short 0
        }
        Move-JobAway $f 'fail'
    } finally {
        if ($stage -and $stageRoot -and $stage.StartsWith($stageRoot) -and (Test-Path -LiteralPath $stage)) {
            try { Remove-Item -LiteralPath $stage -Recurse -Force } catch { }
        }
        if ($zcopy) { try { [IO.File]::Delete($zcopy) } catch { } }
    }
}

function Needs-Admin($files) {
    foreach ($f in $files) {
        try { $j = Read-Kv $f.FullName } catch { continue }
        if (-not $j.ContainsKey('vnyan')) { continue }
        $assem = Join-Path $j.vnyan 'Items\Assemblies'
        if (-not (Test-Path -LiteralPath $assem)) { continue }
        $names = @()
        if ($j.ContainsKey('folders')) { $names = ([string]$j.folders).Split('|') }
        foreach ($name in $names) {
            if ($name -eq '' -or -not (Test-SafeName $name)) { continue }
            $t = Join-Path $assem $name
            if (-not (Test-Path -LiteralPath $t)) { $t = $assem }
            if (-not (Test-Writable $t)) { return $true }
        }
    }
    return $false
}

# What the administrator process runs first. It reads this script once, checks the bytes against the
# hash the plugin passed, and runs a copy from a folder it creates itself, closed to everyone but
# Administrators and SYSTEM (the user only gets read and delete, so the result can be collected).
$bootTemplate = @'
$ErrorActionPreference = 'Stop'
$src = '%SRC%'; $want = '%SHA%'; $dir = '%DIR%'; $tmp = '%TMP%'; $user = '%SID%'
$bytes = [IO.File]::ReadAllBytes($src)
$h = ([BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($bytes))).Replace('-', '').ToLower()
if ($h -ne $want) { exit 3 }
if ([IO.Directory]::Exists($tmp) -or [IO.File]::Exists($tmp)) { exit 4 }
$me = [Security.Principal.WindowsIdentity]::GetCurrent()
$admin = ([Security.Principal.WindowsPrincipal]$me).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
$sec = New-Object Security.AccessControl.DirectorySecurity
$sec.SetAccessRuleProtection($true, $false)
$inh = [Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit'
$none = [Security.AccessControl.PropagationFlags]::None
$allow = [Security.AccessControl.AccessControlType]::Allow
$ids = @('S-1-5-32-544', 'S-1-5-18')
if (-not $admin) { $ids += $me.User.Value }
foreach ($i in $ids) {
    $sid = New-Object Security.Principal.SecurityIdentifier($i)
    $sec.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule($sid, [Security.AccessControl.FileSystemRights]::FullControl, $inh, $none, $allow)))
}
if ($user -match '^S-1-[0-9-]+$') {
    $sid = New-Object Security.Principal.SecurityIdentifier($user)
    $r = [Security.AccessControl.FileSystemRights]'ReadAndExecute, Delete, DeleteSubdirectoriesAndFiles'
    $sec.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule($sid, $r, $inh, $none, $allow)))
}
[void][IO.Directory]::CreateDirectory($tmp, $sec)
$copy = Join-Path $tmp 'updater.ps1'
[IO.File]::WriteAllBytes($copy, $bytes)
& $copy -Mode Apply -Dir $dir -Elevated -Outbox (Join-Path $tmp 'out') %EXTRA%
exit 0
'@

function Esc([string]$s) { return $s.Replace(""'"", ""''"") }

# Runs the administrator copy and hands back the folder it worked in.
function Invoke-ElevatedRun {
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ('vnupd-' + [Guid]::NewGuid().ToString('N'))
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $boot = $bootTemplate.Replace('%SRC%', (Esc $PSCommandPath)).Replace('%SHA%', $selfSha).Replace('%DIR%', (Esc $Dir)).Replace('%TMP%', (Esc $tmp)).Replace('%SID%', $sid)
    # test runs (no administrator rights at all) can point the copy at a local fake of the GitHub API; a real administrator run never gets this
    $extra = ''
    if ($TestElevate -and -not $isAdmin -and $TestApiBase -ne '') { $extra = '-TestApiBase ''' + (Esc $TestApiBase) + '''' }
    $boot = $boot.Replace('%EXTRA%', $extra)
    $enc = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($boot))
    $exe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $argText = '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand ' + $enc
    if ($TestElevate) { $p = Start-Process -FilePath $exe -ArgumentList $argText -Wait -PassThru -WindowStyle Hidden }
    else { $p = Start-Process -FilePath $exe -ArgumentList $argText -Verb RunAs -Wait -PassThru -WindowStyle Hidden }
    return @{ Tmp = $tmp; Exit = $p.ExitCode }
}

# Picks up what the administrator run left in its folder, then closes every job.
function Collect-ElevatedRun($run) {
    $out = Join-Path $run.Tmp 'out'
    $rd = Join-Path $Dir 'results'
    $got = @{}
    try {
        if ([IO.Directory]::Exists($out)) {
            [void][IO.Directory]::CreateDirectory($rd)
            foreach ($rf in @(Get-ChildItem -LiteralPath $out -File -Filter '*.txt' -ErrorAction SilentlyContinue)) {
                if ($rf.Name -notmatch '^[A-Za-z0-9_.-]+\.txt\z' -or $rf.Length -gt 4096) { continue }
                $kv = Read-Kv $rf.FullName
                $got[$rf.Name] = $kv
                [IO.File]::Copy($rf.FullName, (Join-Path $rd $rf.Name), $true)
            }
            $elog = Join-Path $out 'elevated.log'
            if ([IO.File]::Exists($elog)) { [IO.File]::AppendAllText($logFile, [IO.File]::ReadAllText($elog, $utf8), $utf8) }
        }
    } catch { Log ('could not collect the administrator results: ' + $_.Exception.Message) }
    $why = 'the update did not finish'
    if ($run.Exit -eq 3) { $why = 'the update helper changed while it waited. Please run install.bat from the release' }
    foreach ($f in (Get-Jobs)) {
        $j = $null
        try { $j = Read-Kv $f.FullName } catch { }
        $name = ''
        if ($j -ne $null -and $j.ContainsKey('repo')) { $name = ([string]$j.repo).Replace('/', '_') + '.txt' }
        if ($name -ne '' -and $got.ContainsKey($name)) {
            $suffix = 'fail'
            if ($got[$name].status -eq 'ok') { $suffix = 'ok' }
            Move-JobAway $f $suffix
        } else {
            if ($j -ne $null -and $j.ContainsKey('repo')) { Write-Result $j 'fail' $why 0 }
            Move-JobAway $f 'fail'
        }
    }
    try { if ([IO.Directory]::Exists($run.Tmp)) { [IO.Directory]::Delete($run.Tmp, $true) } } catch { Log 'left the administrator work folder in Temp, it can be deleted' }
}

# ---- Apply ----
$mutex = $null
if (-not $Elevated) {
    $got = $false
    try {
        $mutex = New-Object System.Threading.Mutex($false, 'Global\VNyanPluginUpdater')
        try { $got = $mutex.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $got = $true }
    } catch { $got = $false }
    if (-not $got) { Log 'another update helper is already running'; exit 0 }

    Log ('waiting for VNyan (pid ' + $WaitPid + ') to close')
    if ($WaitPid -gt 0) {
        while ($true) {
            $p = Get-Process -Id $WaitPid -ErrorAction SilentlyContinue
            if (-not $p) { break }
            if ($WaitStart -gt 0) {
                try {
                    if ([Math]::Abs($p.StartTime.ToUniversalTime().Ticks - $WaitStart) -gt 30000000) { break }
                } catch { }
            }
            Start-Sleep -Milliseconds 700
        }
        Start-Sleep -Seconds 2
    }
}

try {
    $files = Get-Jobs
    if ($files.Count -eq 0) { Log 'no queued updates'; exit 0 }
    Log ('VNyan closed, ' + $files.Count + ' queued update(s)')
    if (-not $Elevated -and ((Needs-Admin $files) -or ($TestElevate -and -not $isAdmin))) {
        if ($NoElevate) {
            Log 'the plugin folder is write-protected and elevation is switched off'
            foreach ($f in $files) {
                try {
                    $j = Read-Kv $f.FullName
                    Write-Result $j 'fail' 'needs administrator permission' 0
                } catch { }
                Move-JobAway $f 'fail'
            }
            exit 0
        }
        # Do not ask for administrator rights for an update that the administrator run would refuse anyway.
        $keep = @()
        foreach ($f in $files) {
            $j = $null
            try {
                $j = Read-Kv $f.FullName
                [void](Get-ExpectedDigest $j ([IO.Path]::GetFileName([string]$j.zip)))
                $keep += $f
            } catch {
                Log ('not asking for administrator rights for ' + $f.Name + ': ' + $_.Exception.Message)
                if ($j -ne $null -and $j.ContainsKey('repo')) { Write-Result $j 'fail' (Get-Short $_.Exception.Message) 0 }
                Move-JobAway $f 'fail'
            }
        }
        if ($keep.Count -eq 0) { exit 0 }
        Log 'the plugin folder is write-protected, asking for administrator permission'
        $run = $null
        try {
            $run = Invoke-ElevatedRun
            Log ('administrator run finished, exit code ' + $run.Exit)
        } catch {
            Log ('administrator run did not start: ' + $_.Exception.Message)
            foreach ($f in (Get-Jobs)) {
                try { $j = Read-Kv $f.FullName; Write-Result $j 'fail' 'administrator permission was not given' 0 } catch { }
                Move-JobAway $f 'fail'
            }
        }
        if ($run -ne $null) { Collect-ElevatedRun $run }
        exit 0
    }
    foreach ($f in $files) { Process-Job $f }
} finally {
    if ($mutex) { try { $mutex.ReleaseMutex() } catch { } }
}
exit 0
";
    }
    #endregion

    #region WindowPlacer
    /// <summary>
    /// Put on the root of every top-level plugin window by <see cref="PluginChrome.EnsureCloseX"/>.
    /// Opens the window where the user left it (or at a free spot), keeps it on the canvas,
    /// remembers where it was dragged to and raises it when it is clicked. Never throws.
    /// </summary>
    internal sealed class WindowPlacer : MonoBehaviour,
        UnityEngine.EventSystems.IPointerDownHandler, UnityEngine.EventSystems.IEndDragHandler
    {
        const float Margin = 4f;        // gap kept to the canvas edge
        const float HiddenLimit = 0.87f; // share of a window off the canvas before it is brought back
        const float Step = 32f;         // cascade offset
        const float Wrap = 24f;         // where a wrapped cascade starts, from the canvas top-left
        string key = "";
        int madeFrame = -1;
        bool placed;
        Vector2 lastSize;
        GameObject lastSelected;
        bool warned;
        float nextDropdownScan;
        bool loggedDropdowns;
        static Type tmpDropdownType;
        static bool tmpLooked;

        /// <summary>Called from EnsureCloseX. Safe to call more than once.</summary>
        internal static void Attach(RectTransform window)
        {
            try
            {
                if (window == null || window.parent == null) return;
                RectTransform parent = window.parent as RectTransform;
                if (parent == null) return;
                // a popup that lives inside another of our windows keeps its own place
                if (parent.Find(PluginChrome.CloseXName) != null) return;
                WindowPlacer p = window.GetComponent<WindowPlacer>();
                if (p != null) return;
                p = window.gameObject.AddComponent<WindowPlacer>();
                string n = window.name;
                if (n.EndsWith("(Clone)")) n = n.Substring(0, n.Length - 7);
                p.key = n.Trim();
                MakeOpaque(window);
            }
            catch (Exception e) { Debug.LogWarning("[WindowPlacer] attach failed: " + e.Message); }
        }

        // A background that is a little see-through lets the text of a window behind it show.
        static void MakeOpaque(RectTransform window)
        {
            Image img = window.GetComponent<Image>();
            if (img == null) return;
            Color c = img.color;
            if (c.a < 1f && c.a >= 0.9f) { c.a = 1f; img.color = c; }
        }

        void Awake() { madeFrame = Time.frameCount; }

        void OnEnable()
        {
            lastSelected = CurrentSelected();
            // the window is made and hidden in the same frame: nothing to place yet
            if (Time.frameCount == madeFrame) return;
            Place();
        }

        void Update()
        {
            try
            {
                if (!placed && Time.frameCount != madeFrame) Place();
                RectTransform parent = transform.parent as RectTransform;
                if (parent != null)
                {
                    Vector2 sz = parent.rect.size;
                    if (sz != lastSize)
                    {
                        bool first = lastSize.x <= 0f;
                        lastSize = sz;
                        if (!first) ClampNow();
                    }
                }
                if (placed && Time.unscaledTime >= nextDropdownScan) FixDropdowns();
                // a press on a button, slider, box or list is taken by that control and never
                // reaches OnPointerDown, but it does become the selected object
                GameObject sel = CurrentSelected();
                if (sel != lastSelected)
                {
                    lastSelected = sel;
                    if (sel != null && sel.transform.IsChildOf(transform)) Raise();
                }
            }
            catch (Exception e) { Warn(e); }
        }

        public void OnPointerDown(UnityEngine.EventSystems.PointerEventData e)
        {
            try { Raise(); } catch (Exception ex) { Warn(ex); }
        }

        public void OnEndDrag(UnityEngine.EventSystems.PointerEventData e)
        {
            try
            {
                ClampNow();
                RectTransform parent = transform.parent as RectTransform;
                if (parent != null) Save(key, CentreOffset((RectTransform)transform, parent));
            }
            catch (Exception ex) { Warn(ex); }
        }

        void Warn(Exception e)
        {
            if (warned) return;
            warned = true;
            Debug.LogWarning("[WindowPlacer] " + key + ": " + e.Message);
        }

        static GameObject CurrentSelected()
        {
            UnityEngine.EventSystems.EventSystem es = UnityEngine.EventSystems.EventSystem.current;
            return es != null ? es.currentSelectedGameObject : null;
        }

        void Raise()
        {
            Transform p = transform.parent;
            if (p != null && transform.GetSiblingIndex() != p.childCount - 1) transform.SetAsLastSibling();
        }

        // ------------------------------------------------------------ placing

        void Place()
        {
            placed = true;
            try
            {
                RectTransform rt = (RectTransform)transform;
                RectTransform parent = rt.parent as RectTransform;
                if (parent == null) return;
                MakeOpaque(rt);
                lastSize = parent.rect.size;
                Vector2 offset;
                string how;
                if (Load(key, out offset)) how = "saved";
                else offset = FreeSpot(rt, parent, out how);
                SetCentre(rt, parent, offset);
                ClampNow();
                Vector2 o = CentreOffset(rt, parent);
                Debug.Log("[" + key + "] window placed at " + Mathf.RoundToInt(o.x) + "," + Mathf.RoundToInt(o.y) + " (" + how + ")");
                FixDropdowns();
            }
            catch (Exception e) { Warn(e); }
        }

        // Alone: the middle of the canvas. Otherwise one step down and right of the top left corner of the
        // window that is on top; past the canvas edge it starts again at the canvas top left.
        static Vector2 FreeSpot(RectTransform self, RectTransform parent, out string how)
        {
            List<RectTransform> open = new List<RectTransform>();
            RectTransform top = null;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                RectTransform c = parent.GetChild(i) as RectTransform;
                if (c == null || c == self || !c.gameObject.activeInHierarchy) continue;
                if (c.Find(PluginChrome.CloseXName) == null) continue;
                open.Add(c);
                if (top == null) top = c;
            }
            if (top == null) { how = "centre"; return Vector2.zero; }
            how = "free spot";
            Vector2 half = HalfSize(self);
            Rect pr = parent.rect;
            Vector2 topLeft = Centre(top) + new Vector2(-HalfSize(top).x, HalfSize(top).y) + new Vector2(Step, -Step);
            for (int tries = 0; tries < 16; tries++)
            {
                if (topLeft.x + 2f * half.x > pr.xMax - Margin || topLeft.y - 2f * half.y < pr.yMin + Margin)
                    topLeft = new Vector2(pr.xMin + Wrap, pr.yMax - Wrap);
                bool taken = false;
                for (int k = 0; k < open.Count; k++)
                {
                    Vector2 o = Centre(open[k]) + new Vector2(-HalfSize(open[k]).x, HalfSize(open[k]).y);
                    if (Mathf.Abs(o.x - topLeft.x) < 1f && Mathf.Abs(o.y - topLeft.y) < 1f) { taken = true; break; }
                }
                if (!taken) break;
                topLeft += new Vector2(Step, -Step);
            }
            Vector2 centre = topLeft + new Vector2(half.x, -half.y);
            return centre - (Vector2)pr.center;
        }

        // ------------------------------------------------------------ dropdown lists

        // The list of a dropdown made with the default skin has a light background; its item text is
        // white unless the plugin changed it. Light text on a light list cannot be read, so such an item
        // text gets the caption's colour (or dark grey). Dark-themed lists are never touched.
        void FixDropdowns()
        {
            nextDropdownScan = Time.unscaledTime + 2f;
            try
            {
                int n = 0;
                Dropdown[] dds = GetComponentsInChildren<Dropdown>(true);
                for (int i = 0; i < dds.Length; i++)
                    if (FixList(dds[i].itemText, dds[i].captionText, dds[i].template)) n++;
                Type tmp = TmpDropdown();
                if (tmp != null)
                {
                    Component[] arr = GetComponentsInChildren(tmp, true);
                    for (int i = 0; i < arr.Length; i++)
                        if (FixList(Member(arr[i], "itemText") as Graphic, Member(arr[i], "captionText") as Graphic,
                                    Member(arr[i], "template") as RectTransform)) n++;
                }
                if (n > 0 && !loggedDropdowns)
                {
                    loggedDropdowns = true;
                    Debug.Log("[" + key + "] fixed " + n + " dropdown list(s)");
                }
            }
            catch (Exception e) { Warn(e); }
        }

        static Type TmpDropdown()
        {
            if (!tmpLooked)
            {
                tmpLooked = true;
                try
                {
                    System.Reflection.Assembly[] all = AppDomain.CurrentDomain.GetAssemblies();
                    for (int i = 0; i < all.Length && tmpDropdownType == null; i++)
                        tmpDropdownType = all[i].GetType("TMPro.TMP_Dropdown", false);
                }
                catch (Exception) { tmpDropdownType = null; }
            }
            return tmpDropdownType;
        }

        static object Member(object o, string name)
        {
            System.Reflection.PropertyInfo pi = o.GetType().GetProperty(name);
            return pi != null ? pi.GetValue(o, null) : null;
        }

        static float Luma(Color c) { return 0.299f * c.r + 0.587f * c.g + 0.114f * c.b; }

        static bool FixList(Graphic item, Graphic caption, RectTransform template)
        {
            if (item == null || Luma(item.color) <= 0.6f) return false;
            Graphic bg = template != null ? template.GetComponent<Image>() : null;
            if (bg == null)
            {
                Toggle t = item.GetComponentInParent<Toggle>();
                if (t != null) bg = t.targetGraphic;
            }
            if (bg == null || bg.color.a < 0.3f || Luma(bg.color) <= 0.6f) return false;
            Color ink = new Color(0.12f, 0.12f, 0.12f, 1f);
            if (caption != null && Luma(caption.color) <= 0.6f) { ink = caption.color; ink.a = 1f; }
            item.color = ink;
            return true;
        }

        // ------------------------------------------------------------ geometry (parent's local space)

        static Vector2 HalfSize(RectTransform r)
        {
            Vector3 s = r.localScale;
            return new Vector2(r.rect.width * Mathf.Abs(s.x), r.rect.height * Mathf.Abs(s.y)) * 0.5f;
        }

        static Vector2 Centre(RectTransform r)
        {
            Vector3 s = r.localScale;
            return (Vector2)r.localPosition + new Vector2(r.rect.center.x * s.x, r.rect.center.y * s.y);
        }

        // where the window's middle is, measured from the middle of the canvas
        static Vector2 CentreOffset(RectTransform r, RectTransform parent)
        {
            return Centre(r) - (Vector2)parent.rect.center;
        }

        static void SetCentre(RectTransform r, RectTransform parent, Vector2 offset)
        {
            Vector2 centre = offset + (Vector2)parent.rect.center;
            Vector3 s = r.localScale;
            Vector3 lp = r.localPosition;
            r.localPosition = new Vector3(centre.x - r.rect.center.x * s.x, centre.y - r.rect.center.y * s.y, lp.z);
        }

        // Brings a window that is almost entirely off the canvas back into full view. One that only
        // hangs over an edge (parked half out of the way) is left where it is. A window larger than
        // the canvas is pinned to its top left, so the title stays in reach.
        void ClampNow()
        {
            RectTransform rt = (RectTransform)transform;
            RectTransform parent = rt.parent as RectTransform;
            if (parent == null) return;
            Rect pr = parent.rect;
            if (pr.width < 50f || pr.height < 50f) return;
            // a window may hang off the edge; only pull it back when about 87% of it is out of sight
            {
                Vector2 hs = HalfSize(rt), cc = Centre(rt);
                float ox = Mathf.Max(0f, Mathf.Min(cc.x + hs.x, pr.xMax) - Mathf.Max(cc.x - hs.x, pr.xMin));
                float oy = Mathf.Max(0f, Mathf.Min(cc.y + hs.y, pr.yMax) - Mathf.Max(cc.y - hs.y, pr.yMin));
                float area = 4f * hs.x * hs.y;
                if (area > 0f && 1f - ox * oy / area < HiddenLimit) return;
            }
            Vector2 half = HalfSize(rt);
            Vector2 c = Centre(rt);
            float minX = pr.xMin + Margin + half.x, maxX = pr.xMax - Margin - half.x;
            float minY = pr.yMin + Margin + half.y, maxY = pr.yMax - Margin - half.y;
            float x = maxX < minX ? minX : Mathf.Clamp(c.x, minX, maxX);
            float y = maxY < minY ? maxY : Mathf.Clamp(c.y, minY, maxY);
            if (Mathf.Abs(x - c.x) < 0.01f && Mathf.Abs(y - c.y) < 0.01f) return;
            SetCentre(rt, parent, new Vector2(x, y) - (Vector2)pr.center);
        }

        // ------------------------------------------------------------ the saved place (one small text file per window)

        static string FileFor(string k)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < k.Length; i++)
                sb.Append(char.IsLetterOrDigit(k[i]) || k[i] == '-' || k[i] == '_' ? k[i] : '_');
            if (sb.Length == 0) sb.Append("window");
            return Path.Combine(Path.Combine(Application.persistentDataPath, "WindowPlaces"), sb.ToString() + ".txt");
        }

        static bool Load(string k, out Vector2 offset)
        {
            offset = Vector2.zero;
            try
            {
                string path = FileFor(k);
                if (!File.Exists(path)) return false;
                bool gotX = false, gotY = false;
                float x = 0f, y = 0f;
                string[] lines = File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    string l = lines[i].Trim();
                    int eq = l.IndexOf('=');
                    if (eq <= 0) continue;
                    string name = l.Substring(0, eq).Trim();
                    float v;
                    if (!float.TryParse(l.Substring(eq + 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) continue;
                    if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                    if (name == "x") { x = v; gotX = true; }
                    else if (name == "y") { y = v; gotY = true; }
                }
                if (!gotX || !gotY) return false;
                offset = new Vector2(x, y);
                return true;
            }
            catch (Exception) { return false; }
        }

        static void Save(string k, Vector2 offset)
        {
            try
            {
                string path = FileFor(k);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string text = "x=" + offset.x.ToString("0.#", CultureInfo.InvariantCulture) + "\r\n" +
                              "y=" + offset.y.ToString("0.#", CultureInfo.InvariantCulture) + "\r\n";
                File.WriteAllText(path, text);
            }
            catch (Exception) { }
        }
    }
    #endregion
    #region PluginBackup
    /// <summary>A backup folder as the restore list shows it.</summary>
    internal sealed class BackupInfo
    {
        public string Name;       // folder name, e.g. "2026-12-11 14-14-06"
        public string Label;      // "Dec 11, 2:14 PM"
        public DateTime Time;
    }

    /// <summary>
    /// The file side of back up / restore. No UI and no Unity calls, so it can run on a worker thread.
    /// Layout: PluginBackups\&lt;plugin&gt;\&lt;stamp&gt;\ (one folder per backup, the config files inside, the
    /// newest 20 kept) and PluginBackups\&lt;plugin&gt;\pending\ (a chosen backup waiting for the next start).
    /// </summary>
    internal static class PluginBackup
    {
        public const int KeepCount = 20, ListCount = 10;
        public const long MaxBytes = 250L * 1024 * 1024;   // per plugin, the newest backup always stays
        const string StampFormat = "yyyy-MM-dd HH-mm-ss";
        const string PendingName = "pending";
        const string PendingNote = "_backup_name.txt";
        const string BeforeRestore = " before restore";

        public static string RootFor(string baseDir, string plugin)
        {
            string safe = Regex.Replace(plugin ?? "plugin", "[^A-Za-z0-9_. -]", "_").Trim();
            if (safe.Length == 0) safe = "plugin";
            return Path.Combine(Path.Combine(baseDir, "PluginBackups"), safe);
        }

        // the name each config path is stored under: its file or folder name, numbered when two share one
        public static string[] StoredNames(string[] paths)
        {
            string[] names = new string[paths == null ? 0 : paths.Length];
            var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < names.Length; i++)
            {
                string p = paths[i];
                if (string.IsNullOrEmpty(p)) continue;
                string n = Path.GetFileName(p.TrimEnd('\\', '/'));
                if (string.IsNullOrEmpty(n)) continue;
                int c;
                used.TryGetValue(n, out c);
                used[n] = c + 1;
                names[i] = c == 0 ? n : n + "_" + (c + 1);
            }
            return names;
        }

        static bool IsStamp(string name)
        {
            if (name.Length < 19) return false;
            DateTime t;
            return DateTime.TryParseExact(name.Substring(0, 19), StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out t)
                   && (name.Length == 19 || name[19] == ' ');
        }

        /// <summary>Copies the config files into a new backup folder. Returns its name, or null when none of them exist.</summary>
        public static string Backup(string root, string[] paths, string suffix)
        {
            return Backup(root, paths, suffix, null);
        }

        /// <param name="protect">A backup that pruning must not delete (the one about to be restored). May be null.</param>
        public static string Backup(string root, string[] paths, string suffix, string protect)
        {
            string[] names = StoredNames(paths);
            Directory.CreateDirectory(root);
            string work = Path.Combine(root, "_writing");
            DeleteDir(work);
            Directory.CreateDirectory(work);
            int copied = 0;
            for (int i = 0; i < names.Length; i++)
                if (names[i] != null) copied += CopyAny(paths[i], Path.Combine(work, names[i]));
            if (copied == 0) { DeleteDir(work); return null; }
            string stamp = DateTime.Now.ToString(StampFormat, CultureInfo.InvariantCulture) + (suffix ?? "");
            string name = stamp;
            int k = 2;
            while (Directory.Exists(Path.Combine(root, name))) name = stamp + " (" + (k++) + ")";
            Directory.Move(work, Path.Combine(root, name));
            Prune(root, name, protect);
            return name;
        }

        /// <summary>
        /// Keeps the newest KeepCount backups and, going from the newest, stops keeping once the plugin's
        /// whole backup folder passes MaxBytes. The two named backups and "pending" are never deleted.
        /// </summary>
        public static void Prune(string root, string keep1, string keep2)
        {
            var all = Folders(root);
            long total = 0;
            string pending = Path.Combine(root, PendingName);
            if (Directory.Exists(pending)) total += DirSize(pending);
            for (int i = 0; i < all.Count; i++)
            {
                string n = all[i];
                bool must = n == keep1 || n == keep2;
                string full = Path.Combine(root, n);
                long size = DirSize(full);
                if (!must && (i >= KeepCount || total + size > MaxBytes)) { DeleteDir(full); continue; }
                total += size;
            }
        }

        static long DirSize(string d)
        {
            long n = 0;
            try
            {
                foreach (string f in Directory.GetFiles(d)) n += new FileInfo(f).Length;
                foreach (string s in Directory.GetDirectories(d)) n += DirSize(s);
            }
            catch { }
            return n;
        }

        // stamp folders, newest first
        static List<string> Folders(string root)
        {
            var names = new List<string>();
            if (!Directory.Exists(root)) return names;
            foreach (string d in Directory.GetDirectories(root))
            {
                string n = Path.GetFileName(d);
                if (IsStamp(n)) names.Add(n);
            }
            names.Sort(StringComparer.Ordinal);
            names.Reverse();
            return names;
        }

        public static List<BackupInfo> List(string root, int max)
        {
            var res = new List<BackupInfo>();
            foreach (string n in Folders(root))
            {
                if (res.Count >= max) break;
                BackupInfo b = new BackupInfo();
                b.Name = n;
                DateTime.TryParseExact(n.Substring(0, 19), StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out b.Time);
                b.Label = b.Time.ToString("MMM d, h:mm tt", CultureInfo.InvariantCulture);
                if (n.IndexOf(BeforeRestore, StringComparison.Ordinal) >= 0) b.Label += "  (saved before a restore)";
                res.Add(b);
            }
            return res;
        }

        /// <summary>Copies backup <paramref name="name"/> to the pending folder, replacing any earlier pick.</summary>
        public static void Stage(string root, string name, string[] paths)
        {
            string src = Path.Combine(root, name);
            if (!IsStamp(name) || !Directory.Exists(src)) throw new IOException("that backup is gone");
            string pending = Path.Combine(root, PendingName);
            DeleteDir(pending);
            string tmp = Path.Combine(root, "_staging");
            DeleteDir(tmp);
            CopyAny(src, tmp);
            File.WriteAllText(Path.Combine(tmp, PendingNote), name);
            Directory.Move(tmp, pending);
        }

        /// <summary>Puts the pending files over the config paths. Returns the backup's name, or null when nothing was pending.</summary>
        public static string ApplyPending(string root, string[] paths, Action<string> log)
        {
            string pending = Path.Combine(root, PendingName);
            if (!Directory.Exists(pending)) return null;
            string name = "(unknown)";
            try { string f = Path.Combine(pending, PendingNote); if (File.Exists(f)) name = File.ReadAllText(f).Trim(); } catch { }
            string[] names = StoredNames(paths);
            try
            {
                for (int i = 0; i < names.Length; i++)
                {
                    if (names[i] == null) continue;
                    string from = Path.Combine(pending, names[i]);
                    if (!File.Exists(from) && !Directory.Exists(from)) continue;
                    try
                    {
                        string dir = Path.GetDirectoryName(paths[i]);
                        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                        CopyAny(from, paths[i]);
                    }
                    catch (Exception e) { if (log != null) log("could not restore " + names[i] + ": " + e.Message); }
                }
            }
            finally { DeleteDir(pending); }
            return name;
        }

        // ---- copying

        // a file or a whole folder; returns how many files were copied
        static int CopyAny(string src, string dst)
        {
            if (File.Exists(src)) { CopyFile(src, dst); return 1; }
            if (!Directory.Exists(src)) return 0;
            int n = 0;
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src)) { CopyFile(f, Path.Combine(dst, Path.GetFileName(f))); n++; }
            foreach (string d in Directory.GetDirectories(src)) n += CopyAny(d, Path.Combine(dst, Path.GetFileName(d)));
            return n;
        }

        // File.Copy (no big strings in memory); when the plugin still has the file open for writing, read it shared
        static void CopyFile(string src, string dst)
        {
            try { File.Copy(src, dst, true); return; }
            catch (IOException) { }
            using (FileStream a = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (FileStream b = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                byte[] buf = new byte[1 << 16];
                int r;
                while ((r = a.Read(buf, 0, buf.Length)) > 0) b.Write(buf, 0, r);
            }
        }

        static void DeleteDir(string d)
        {
            try { if (Directory.Exists(d)) Directory.Delete(d, true); } catch { }
        }
    }
    #endregion
}
