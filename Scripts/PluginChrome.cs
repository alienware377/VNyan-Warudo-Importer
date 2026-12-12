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
            AddBackupButtons(window, pluginName, configPaths, saveNow, null);
        }

        /// <summary>
        /// Same, and "Saved a backup" style messages go to <paramref name="say"/> (the plugin's status line, which stays
        /// visible) instead of a small note next to the buttons. Works before and after <see cref="CapWindow"/>.
        /// </summary>
        public static void AddBackupButtons(GameObject window, string pluginName, string[] configPaths, Action saveNow, Action<string> say)
        {
            try
            {
                if (window == null || string.IsNullOrEmpty(pluginName)) return;
                RectTransform wrt = window.GetComponent<RectTransform>();
                if (wrt == null) return;
                Transform have = wrt.Find(BackupHostName);
                BackupUi ui = have != null ? have.GetComponent<BackupUi>() : null;
                if (ui != null) { ui.Setup(wrt, pluginName, configPaths, saveNow); ui.say = say; return; }
                GameObject host = new GameObject(BackupHostName, typeof(RectTransform));
                host.GetComponent<RectTransform>().SetParent(wrt, false);
                ui = host.AddComponent<BackupUi>();
                ui.Setup(wrt, pluginName, configPaths, saveNow);
                ui.say = say;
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
            internal Action<string> say;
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

            // where the rows are: the scroll area of a capped window, else the window itself
            RectTransform Frame() { return ContentRoot(window); }

            // ---- the two buttons in the bottom row

            public void BuildButtons()
            {
                const float gapToRow = 6f, pair = 4f;
                float L, R, top, bottom;
                RectTransform window = Frame();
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
                PlaceButton(window, "Back up", R - bw - pair - bw, R - bw - pair, bottom, h, delegate { OnBackup(); });
                PlaceButton(window, "Restore", R - bw, R, bottom, h, delegate { OnRestore(); });
            }

            // bottom-right anchored, so the buttons stay in the corner whatever the window does
            void PlaceButton(RectTransform window, string label, float left, float right, float bottom, float h, UnityAction onClick)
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

            // ---- the short note

            // Goes to the plugin's status line when it gave one. Otherwise a small note right under the buttons,
            // in the same place as the buttons (inside the section and the scroll area they are in).
            void ShowNote(string text)
            {
                if (window == null) return;
                if (say != null)
                {
                    try { say(text); } catch (Exception e) { Say("status line: " + e.Message); }
                    return;
                }
                Transform bt = FindDeep(window, "Btn_Restore");
                RectTransform btn = bt as RectTransform;
                RectTransform host = btn != null ? btn.parent as RectTransform : window;
                if (host == null) host = window;
                if (noteRt == null || noteRt.parent != host)
                {
                    Transform old = FindDeep(window, BackupNoteName);
                    if (old != null) UnityEngine.Object.Destroy(old.gameObject);
                    GameObject go = new GameObject(BackupNoteName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                    noteRt = go.GetComponent<RectTransform>();
                    noteRt.SetParent(host, false);
                    go.GetComponent<Image>().color = new Color(0.08f, 0.10f, 0.11f, 0.96f);
                    go.GetComponent<Image>().raycastTarget = false;
                    noteText = MakeText(noteRt, "", font, 11, FontStyle.Normal);
                    noteText.color = new Color(0.88f, 0.96f, 0.90f, 1f);
                }
                noteText.text = text;
                float w = Mathf.Min(host.rect.width - 16f, text.Length * 6.4f + 18f);
                float right = host.rect.width - 10f, below = 0f;
                if (btn != null)
                {
                    Vector3[] c = new Vector3[4];
                    btn.GetWorldCorners(c);
                    Vector3 a = host.InverseTransformPoint(c[0]), z = host.InverseTransformPoint(c[2]);
                    right = z.x - host.rect.xMin;
                    below = host.rect.yMax - a.y + 2f;
                }
                noteRt.anchorMin = new Vector2(0f, 1f);
                noteRt.anchorMax = new Vector2(0f, 1f);
                noteRt.pivot = new Vector2(1f, 1f);
                noteRt.sizeDelta = new Vector2(w, 20f);
                noteRt.anchoredPosition = new Vector2(right, -below);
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


        // ------------------------------------------------------------------ window cap, title sections, help chips, side panels
        // Shared window pieces (2026-12-11). All of it is opt-in: nothing runs until a plugin calls it.
        // Order for a plugin: build the window as before, then CapWindow, then TitleTree.Build, then HelpChips.
        // The calls and what plugin code has to change are described in UI_API.md.

        const string CapViewName = "Cap_View";
        const string CapContentName = "Cap_Content";
        const string CapBarName = "Cap_Bar";

        /// <summary>Settings for <see cref="CapWindow"/>.</summary>
        public sealed class CapOptions
        {
            /// <summary>Height of the part that never scrolls (title bar, status line), measured from the window top.</summary>
            public float HeaderHeight = 58f;
            /// <summary>The window is at most the canvas height minus this.</summary>
            public float Margin = 24f;
            /// <summary>The window is never made shorter than this just because the canvas is small.</summary>
            public float MinHeight = 200f;
            /// <summary>Default height of the window as a share of the canvas height (the owner wants about three quarters of the screen).</summary>
            public float HeightFraction = 0.75f;
            /// <summary>The default height is never below this (canvas units), unless the canvas is smaller than this plus the margin.</summary>
            public float HeightFloor = 420f;
            /// <summary>Per-window override of the default height in canvas units; 0 = use HeightFraction and HeightFloor. Still never above canvas minus Margin.</summary>
            public float Height = 0f;
            /// <summary>The resize grip cannot make the window shorter than this.</summary>
            public float GripMin = 300f;
            /// <summary>Show the resize grip at the bottom edge (the chosen height is remembered).</summary>
            public bool Resizable = true;
            /// <summary>Name the chosen height is remembered under (file WindowPlaces\&lt;key&gt;.height.txt). Null = the window's name.</summary>
            public string MemoryKey = null;
            /// <summary>Direct children of the window that stay where they are and never scroll (Title, Label_Status ...).</summary>
            public string[] Pinned = new string[0];
            /// <summary>More direct children to leave alone (side panels, popups). Anything outside the window sideways is left alone too.</summary>
            public string[] Keep = new string[0];
        }

        /// <summary>
        /// Wraps everything below the title bar into a masked, scrollable area with a slim scroll bar. After this the
        /// window is never taller than its canvas minus the margin, and it follows the plugin growing or shrinking its
        /// content (<see cref="SetContentHeight"/>, <see cref="GrowContent"/>) and the canvas changing size. The rows keep
        /// their coordinates (they are now children of <see cref="ContentRoot"/>, whose top-left is the old window
        /// top-left), so existing layout code keeps working as long as it uses ContentHeight instead of the window's
        /// own height. Safe to call twice. Returns false (and changes nothing) when it fails.
        /// </summary>
        public static bool CapWindow(RectTransform window, CapOptions options)
        {
            try
            {
                if (window == null) return false;
                if (options == null) options = new CapOptions();
                WindowCap have = window.GetComponent<WindowCap>();
                if (have != null) { have.opt = options; have.Apply(); return true; }

                float w = window.rect.width, h = window.rect.height;
                GameObject vgo = new GameObject(CapViewName, typeof(RectTransform), typeof(RectMask2D));
                RectTransform view = (RectTransform)vgo.transform;
                view.SetParent(window, false);
                view.anchorMin = Vector2.zero;
                view.anchorMax = Vector2.one;
                view.pivot = new Vector2(0f, 1f);
                view.offsetMin = Vector2.zero;
                view.offsetMax = new Vector2(0f, -options.HeaderHeight);

                GameObject cgo = new GameObject(CapContentName, typeof(RectTransform));
                RectTransform content = (RectTransform)cgo.transform;
                content.SetParent(view, false);
                content.anchorMin = new Vector2(0f, 1f);
                content.anchorMax = new Vector2(0f, 1f);
                content.pivot = new Vector2(0f, 1f);
                content.sizeDelta = new Vector2(w, h);
                content.anchoredPosition = new Vector2(0f, options.HeaderHeight);

                List<RectTransform> move = new List<RectTransform>();
                for (int i = 0; i < window.childCount; i++)
                {
                    RectTransform c = window.GetChild(i) as RectTransform;
                    if (c == null || c == view) continue;
                    if (StaysOnWindow(window, c, options)) continue;
                    move.Add(c);
                }
                for (int i = 0; i < move.Count; i++) move[i].SetParent(content, false);

                WindowCap cap = window.gameObject.AddComponent<WindowCap>();
                cap.win = window;
                cap.view = view;
                cap.content = content;
                cap.opt = options;
                cap.full = h;
                cap.BuildBar();
                if (options.Resizable) cap.grip = AddResizeGrip(window, options, delegate { cap.Apply(); });
                cap.Apply();
                Debug.Log("[" + window.name + "] window cap: " + move.Count + " row(s) moved into the scroll area, height " + Mathf.RoundToInt(h)
                    + ", shown " + Mathf.RoundToInt(window.rect.height));
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[" + (window != null ? window.name : "window") + "] window cap failed: " + e.Message);
                return false;
            }
        }

        // Children that are not part of the scrolled rows: pinned and kept ones, the chrome's own, side panels.
        static bool StaysOnWindow(RectTransform window, RectTransform c, CapOptions o)
        {
            string n = c.name;
            if (n == CloseXName || n == UpdateName || n == BackupHostName || n == RestorePopupName || n == BackupNoteName || n == "Panel_UpdatePopup") return true;
            if (n.StartsWith("Cap_")) return true;
            if (o.Pinned != null && Array.IndexOf(o.Pinned, n) >= 0) return true;
            if (o.Keep != null && Array.IndexOf(o.Keep, n) >= 0) return true;
            if (c.GetComponent<SidePanelFollower>() != null) return true;
            Vector3 mid = window.InverseTransformPoint(c.TransformPoint(c.rect.center));
            float x = mid.x - window.rect.xMin;
            return x < 0f || x > window.rect.width;
        }

        // ------------------------------------------------------------------ height limit and resize grip

        static string SizeFile(string key)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < key.Length; i++)
                sb.Append(char.IsLetterOrDigit(key[i]) || key[i] == '-' || key[i] == '_' ? key[i] : '_');
            if (sb.Length == 0) sb.Append("window");
            return Path.Combine(Path.Combine(Application.persistentDataPath, "WindowPlaces"), sb.ToString() + ".height.txt");
        }

        static string SizeKey(RectTransform window, CapOptions o)
        {
            if (o != null && !string.IsNullOrEmpty(o.MemoryKey)) return o.MemoryKey;
            string n = window.name;
            if (n.EndsWith("(Clone)")) n = n.Substring(0, n.Length - 7);
            return n.Trim();
        }

        static float LoadHeight(string key)
        {
            try
            {
                string path = SizeFile(key);
                if (!File.Exists(path)) return 0f;
                string[] lines = File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    string l = lines[i].Trim();
                    if (!l.StartsWith("h=")) continue;
                    float v;
                    if (float.TryParse(l.Substring(2).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 50f && v < 20000f) return v;
                }
            }
            catch (Exception) { }
            return 0f;
        }

        static void SaveHeight(string key, float h)
        {
            try
            {
                string path = SizeFile(key);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, "h=" + h.ToString("0.#", CultureInfo.InvariantCulture) + "\r\n");
            }
            catch (Exception) { }
        }

        // the limit for a window given a chosen height (0 = none chosen)
        static float LimitFor(RectTransform window, CapOptions o, float chosen)
        {
            RectTransform p = window.parent as RectTransform;
            if (p == null || p.rect.height < 50f) return chosen > 0f ? chosen : 100000f;
            float ch = p.rect.height;
            float capMax = Mathf.Max(o.MinHeight, ch - o.Margin);
            float floor = Mathf.Min(o.GripMin, capMax);
            float def = o.Height > 0f ? o.Height : Mathf.Max(o.HeightFloor, o.HeightFraction * ch);
            float h = chosen > 0f ? chosen : def;
            return Mathf.Clamp(h, floor, capMax);
        }

        /// <summary>
        /// The tallest this window may be right now: the height the user dragged it to with the grip (remembered between
        /// runs), else about 55% of the canvas (at least 420 units), always within the canvas minus the margin. Windows that
        /// do their own scrolling use this instead of their own "canvas minus 24" and call <see cref="AddResizeGrip"/>.
        /// </summary>
        public static float HeightLimit(RectTransform window, CapOptions options)
        {
            if (options == null) options = new CapOptions();
            ResizeGrip g = window.GetComponent<ResizeGrip>();
            return LimitFor(window, options, g != null ? g.chosen : LoadHeight(SizeKey(window, options)));
        }

        /// <summary>
        /// Adds a small grip at the bottom edge of the window: dragging it makes the window taller or shorter (between
        /// options.GripMin and the canvas minus the margin) and the height is remembered per window. <paramref name="changed"/>
        /// runs while dragging; it must lay the window out again, using <see cref="HeightLimit"/> as the tallest it may be
        /// (a window made with CapWindow does this by itself). Safe to call twice. Returns null when it fails.
        /// </summary>
        public static ResizeGrip AddResizeGrip(RectTransform window, CapOptions options, Action changed)
        {
            try
            {
                if (window == null) return null;
                if (options == null) options = new CapOptions();
                ResizeGrip g = window.GetComponent<ResizeGrip>();
                if (g == null)
                {
                    g = window.gameObject.AddComponent<ResizeGrip>();
                    g.key = SizeKey(window, options);
                    g.chosen = LoadHeight(g.key);
                    g.Build(window);
                }
                g.opt = options;
                g.changed = changed;
                return g;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[" + (window != null ? window.name : "window") + "] resize grip failed: " + e.Message);
                return null;
            }
        }

        /// <summary>Lives on a window: holds the chosen height and the grip at the bottom edge.</summary>
        public sealed class ResizeGrip : MonoBehaviour
        {
            internal RectTransform win, hit, pill;
            internal CapOptions opt = new CapOptions();
            internal string key = "";
            internal float chosen;          // 0 = nothing chosen yet
            internal Action changed;
            Image pillImg;

            internal void Build(RectTransform window)
            {
                win = window;
                GameObject h = new GameObject("Cap_Grip", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                hit = (RectTransform)h.transform;
                hit.SetParent(window, false);
                hit.anchorMin = new Vector2(0f, 0f);
                hit.anchorMax = new Vector2(1f, 0f);
                hit.pivot = new Vector2(0.5f, 0f);
                hit.sizeDelta = new Vector2(0f, 12f);
                hit.anchoredPosition = Vector2.zero;
                Image hi = h.GetComponent<Image>();
                hi.color = new Color(1f, 1f, 1f, 0.004f);
                GameObject pl = new GameObject("Pill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                pill = (RectTransform)pl.transform;
                pill.SetParent(hit, false);
                pill.anchorMin = new Vector2(0.5f, 0f);
                pill.anchorMax = new Vector2(0.5f, 0f);
                pill.pivot = new Vector2(0.5f, 0f);
                pill.sizeDelta = new Vector2(64f, 4f);
                pill.anchoredPosition = new Vector2(0f, 3f);
                pillImg = pl.GetComponent<Image>();
                pillImg.color = new Color(0.78f, 0.82f, 0.9f, 0.45f);
                pillImg.raycastTarget = false;
                GripDrag d = h.AddComponent<GripDrag>();
                d.grip = this;
                hit.SetAsLastSibling();
            }

            internal void Show(bool on)
            {
                if (hit != null && hit.gameObject.activeSelf != on) hit.gameObject.SetActive(on);
            }

            internal void Hover(bool on)
            {
                if (pillImg != null) pillImg.color = new Color(0.9f, 0.94f, 1f, on ? 0.9f : 0.45f);
            }

            /// <summary>Sets the chosen height (clamped), lays the window out again. save: remember it for the next run.</summary>
            public void SetHeight(float h, bool save)
            {
                chosen = LimitFor(win, opt, h);
                if (changed != null) changed();
                if (save) SaveHeight(key, chosen);
            }

            /// <summary>The chosen height, 0 when the user never chose one.</summary>
            public float Chosen { get { return chosen; } }
        }

        internal sealed class GripDrag : MonoBehaviour, UnityEngine.EventSystems.IBeginDragHandler,
            UnityEngine.EventSystems.IDragHandler, UnityEngine.EventSystems.IEndDragHandler,
            UnityEngine.EventSystems.IPointerEnterHandler, UnityEngine.EventSystems.IPointerExitHandler,
            UnityEngine.EventSystems.IPointerDownHandler
        {
            internal ResizeGrip grip;
            float offset;
            bool dragging;

            bool Pointer(UnityEngine.EventSystems.PointerEventData e, out float y)
            {
                y = 0f;
                RectTransform canvas = grip.win.parent as RectTransform;
                if (canvas == null) return false;
                Vector2 lp;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, e.position, e.pressEventCamera, out lp)) return false;
                y = lp.y;
                return true;
            }

            public void OnPointerDown(UnityEngine.EventSystems.PointerEventData e) { }
            public void OnPointerEnter(UnityEngine.EventSystems.PointerEventData e) { grip.Hover(true); }
            public void OnPointerExit(UnityEngine.EventSystems.PointerEventData e) { if (!dragging) grip.Hover(false); }

            public void OnBeginDrag(UnityEngine.EventSystems.PointerEventData e)
            {
                try
                {
                    float y;
                    if (!Pointer(e, out y)) return;
                    RectTransform w = grip.win;
                    float s = Mathf.Abs(w.localScale.y);
                    float top = w.localPosition.y + (1f - w.pivot.y) * w.rect.height * s;
                    offset = y - (top - w.rect.height * s);
                    dragging = true;
                }
                catch (Exception) { dragging = false; }
            }

            public void OnDrag(UnityEngine.EventSystems.PointerEventData e)
            {
                try
                {
                    if (!dragging) return;
                    float y;
                    if (!Pointer(e, out y)) return;
                    RectTransform w = grip.win;
                    RectTransform canvas = (RectTransform)w.parent;
                    float s = Mathf.Abs(w.localScale.y);
                    float top = w.localPosition.y + (1f - w.pivot.y) * w.rect.height * s;
                    float h = (top - (y - offset)) / s;
                    // not past the bottom of the canvas while dragging (it would push the window up under the pointer)
                    float room = (top - (canvas.rect.yMin + 4f)) / s;
                    if (room > grip.opt.GripMin) h = Mathf.Min(h, room);
                    grip.SetHeight(h, false);
                }
                catch (Exception) { }
            }

            public void OnEndDrag(UnityEngine.EventSystems.PointerEventData e)
            {
                dragging = false;
                grip.Hover(false);
                try { SaveHeight(grip.key, grip.chosen); } catch (Exception) { }
            }
        }

        /// <summary>Where the rows of a capped window live (its top-left is the window's old top-left). The window itself when it is not capped.</summary>
        public static RectTransform ContentRoot(RectTransform window)
        {
            if (window == null) return null;
            WindowCap cap = window.GetComponent<WindowCap>();
            return cap != null && cap.content != null ? cap.content : window;
        }

        /// <summary>The full height of the rows (what the window's own height used to be). Not the shown height.</summary>
        public static float ContentHeight(RectTransform window)
        {
            if (window == null) return 0f;
            WindowCap cap = window.GetComponent<WindowCap>();
            return cap != null ? cap.full : window.rect.height;
        }

        /// <summary>Sets the full height of the rows. The window grows or shrinks to fit (never past the cap), the top stays where it was.</summary>
        public static void SetContentHeight(RectTransform window, float height)
        {
            if (window == null) return;
            WindowCap cap = window.GetComponent<WindowCap>();
            if (cap != null) cap.SetFull(height);
            else ResizeKeepTop(window, height, true);
        }

        /// <summary>Same as SetContentHeight(window, ContentHeight(window) + delta).</summary>
        public static void GrowContent(RectTransform window, float delta)
        {
            SetContentHeight(window, ContentHeight(window) + delta);
        }

        /// <summary>The shown height of the window right now.</summary>
        public static float ShownHeight(RectTransform window)
        {
            return window == null ? 0f : window.rect.height;
        }

        /// <summary>Scrolls a capped window so the rows between two y values (measured down from the content top) are in view.</summary>
        public static void ScrollIntoView(RectTransform window, float top, float bottom)
        {
            WindowCap cap = window != null ? window.GetComponent<WindowCap>() : null;
            if (cap != null) cap.ShowRange(top, bottom);
        }

        /// <summary>Finds a descendant by name (depth first), also inside the scroll area and the title sections. Null when there is none.</summary>
        public static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform f = FindDeep(root.GetChild(i), name);
                if (f != null) return f;
            }
            return null;
        }

        /// <summary>Visits the direct children of the rows (the window's own children plus every row in the scroll area and the sections).</summary>
        public static List<RectTransform> AllRows(RectTransform window)
        {
            List<RectTransform> list = new List<RectTransform>();
            if (window == null) return list;
            CollectRows(ContentRoot(window), list);
            return list;
        }

        static void CollectRows(Transform t, List<RectTransform> list)
        {
            for (int i = 0; i < t.childCount; i++)
            {
                RectTransform c = t.GetChild(i) as RectTransform;
                if (c == null) continue;
                if (c.name.StartsWith("Tree_Sec_")) CollectRows(c, list);
                else list.Add(c);
            }
        }

        // Changes a window's height, keeps its top edge where it was. When it grows past the bottom of the canvas it moves up.
        internal static void ResizeKeepTop(RectTransform rt, float h, bool pullUp)
        {
            float old = rt.rect.height;
            if (Mathf.Abs(old - h) < 0.01f) return;
            RectTransform cp = rt.parent as RectTransform;
            bool wasTooTall = cp != null && cp.rect.height > 50f && old > cp.rect.height - 4f;
            float s = Mathf.Abs(rt.localScale.y);
            float top = rt.localPosition.y + (1f - rt.pivot.y) * old * s;
            rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, h);
            Vector3 lp = rt.localPosition;
            lp.y = top - (1f - rt.pivot.y) * h * s;
            rt.localPosition = lp;
            if (wasTooTall) ClampVertical(rt);
            else if (pullUp && h > old) KeepBottomOnCanvas(rt);
        }

        /// <summary>Moves a window that is no taller than the canvas so its top and bottom are both on the canvas (top first).</summary>
        internal static void ClampVertical(RectTransform rt)
        {
            RectTransform p = rt.parent as RectTransform;
            if (p == null || p.rect.height < 50f) return;
            Rect pr = p.rect;
            float s = Mathf.Abs(rt.localScale.y);
            float h = rt.rect.height * s;
            Vector3 lp = rt.localPosition;
            float top = lp.y + (1f - rt.pivot.y) * h;
            float bottom = top - h;
            if (bottom < pr.yMin + 4f) top += pr.yMin + 4f - bottom;
            if (top > pr.yMax - 4f) top = pr.yMax - 4f;
            lp.y = top - (1f - rt.pivot.y) * h;
            rt.localPosition = lp;
        }

        static void KeepBottomOnCanvas(RectTransform rt)
        {
            RectTransform p = rt.parent as RectTransform;
            if (p == null || p.rect.height < 50f) return;
            Rect pr = p.rect;
            float s = Mathf.Abs(rt.localScale.y);
            Vector3 lp = rt.localPosition;
            float top = lp.y + (1f - rt.pivot.y) * rt.rect.height * s;
            float bottom = top - rt.rect.height * s;
            float minBottom = pr.yMin + 4f;
            if (bottom >= minBottom) return;
            float up = Mathf.Min(minBottom - bottom, Mathf.Max(0f, pr.yMax - 4f - top));
            lp.y += up;
            rt.localPosition = lp;
        }

        /// <summary>The runner on a capped window: clips and scrolls the rows, draws the bar, follows the canvas.</summary>
        internal sealed class WindowCap : MonoBehaviour, UnityEngine.EventSystems.IScrollHandler
        {
            internal RectTransform win, view, content, bar, handle;
            internal ResizeGrip grip;
            internal CapOptions opt = new CapOptions();
            internal float full, scroll;
            Vector2 lastCanvas;
            float lastW;
            bool warned;
            const float BarW = 7f;

            // the strip at the bottom that the rows never run into (the resize grip sits there)
            internal float Reserve() { return grip != null ? 12f : 0f; }

            // the tallest the window may be right now: what the user dragged it to, else the default, within the canvas
            internal float CapHeight() { return HeightLimit(win, opt); }

            internal void SetFull(float h)
            {
                full = Mathf.Max(h, opt.HeaderHeight + 40f);
                Apply();
            }

            internal void Apply()
            {
                try
                {
                    if (win == null || content == null) return;
                    float res = Reserve();
                    float vis = Mathf.Min(full + res, CapHeight());
                    ResizeKeepTop(win, vis, true);
                    view.offsetMin = new Vector2(0f, res);
                    float max = Mathf.Max(0f, full - (vis - res));
                    scroll = Mathf.Clamp(scroll, 0f, max);
                    float w = win.rect.width;
                    lastW = w;
                    content.sizeDelta = new Vector2(w, full);
                    content.anchoredPosition = new Vector2(0f, opt.HeaderHeight + scroll);
                    RectTransform p = win.parent as RectTransform;
                    lastCanvas = p != null ? p.rect.size : Vector2.zero;
                    UpdateBar(vis, max);
                }
                catch (Exception e)
                {
                    if (!warned) { warned = true; Debug.LogWarning("[" + win.name + "] window cap: " + e.Message); }
                }
            }

            void OnEnable() { if (content != null) Apply(); }

            void LateUpdate()
            {
                RectTransform p = win != null ? win.parent as RectTransform : null;
                if (p == null) return;
                if (p.rect.size != lastCanvas || Mathf.Abs(win.rect.width - lastW) > 0.1f)
                {
                    bool canvasChanged = p.rect.size != lastCanvas && lastCanvas.y > 0f;
                    Apply();
                    if (canvasChanged) ClampVertical(win);
                }
            }

            public void OnScroll(UnityEngine.EventSystems.PointerEventData e)
            {
                float max = Mathf.Max(0f, full - (win.rect.height - Reserve()));
                if (max <= 0.5f) return;
                scroll = Mathf.Clamp(scroll - e.scrollDelta.y * 40f, 0f, max);
                Apply();
                e.Use();
            }

            internal void SeekFraction(float t)
            {
                float max = Mathf.Max(0f, full - (win.rect.height - Reserve()));
                scroll = Mathf.Clamp01(t) * max;
                Apply();
            }

            internal void ShowRange(float top, float bottom)
            {
                float vis = win.rect.height - Reserve();
                if (top < opt.HeaderHeight + scroll) scroll = top - opt.HeaderHeight - 4f;
                else if (bottom > vis + scroll) scroll = bottom - vis + 4f;
                Apply();
            }

            internal void BuildBar()
            {
                GameObject b = new GameObject(CapBarName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                bar = (RectTransform)b.transform;
                bar.SetParent(win, false);
                bar.anchorMin = new Vector2(1f, 1f);
                bar.anchorMax = new Vector2(1f, 1f);
                bar.pivot = new Vector2(1f, 1f);
                b.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.10f);
                GameObject hgo = new GameObject("Cap_Handle", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                handle = (RectTransform)hgo.transform;
                handle.SetParent(bar, false);
                handle.anchorMin = new Vector2(0f, 1f);
                handle.anchorMax = new Vector2(0f, 1f);
                handle.pivot = new Vector2(0f, 1f);
                Image hi = hgo.GetComponent<Image>();
                hi.color = new Color(0.78f, 0.82f, 0.9f, 0.55f);
                hi.raycastTarget = false;
                CapBar cb = b.AddComponent<CapBar>();
                cb.cap = this;
                bar.SetAsLastSibling();
            }

            void UpdateBar(float vis, float max)
            {
                if (grip != null) grip.Show(full > opt.GripMin + 20f);
                if (bar == null) return;
                bool show = max > 0.5f;
                if (bar.gameObject.activeSelf != show) bar.gameObject.SetActive(show);
                if (!show) return;
                float trackTop = opt.HeaderHeight + 3f;
                float trackH = Mathf.Max(20f, vis - trackTop - 14f);
                bar.sizeDelta = new Vector2(BarW, trackH);
                bar.anchoredPosition = new Vector2(-4f, -trackTop);
                float viewH = vis - opt.HeaderHeight - Reserve();
                float ext = Mathf.Max(1f, full - opt.HeaderHeight);
                float hh = Mathf.Clamp(trackH * viewH / ext, 24f, trackH);
                float t = scroll / max;
                handle.sizeDelta = new Vector2(BarW, hh);
                handle.anchoredPosition = new Vector2(0f, -t * (trackH - hh));
            }
        }

        internal sealed class CapBar : MonoBehaviour, UnityEngine.EventSystems.IPointerDownHandler,
            UnityEngine.EventSystems.IBeginDragHandler, UnityEngine.EventSystems.IDragHandler
        {
            internal WindowCap cap;
            public void OnPointerDown(UnityEngine.EventSystems.PointerEventData e) { Seek(e); }
            public void OnBeginDrag(UnityEngine.EventSystems.PointerEventData e) { }
            public void OnDrag(UnityEngine.EventSystems.PointerEventData e) { Seek(e); }
            void Seek(UnityEngine.EventSystems.PointerEventData e)
            {
                try
                {
                    RectTransform tr = (RectTransform)transform;
                    Vector2 lp;
                    if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(tr, e.position, e.pressEventCamera, out lp)) return;
                    float hh = cap.handle != null ? cap.handle.rect.height : 24f;
                    float span = Mathf.Max(1f, tr.rect.height - hh);
                    cap.SeekFraction((-lp.y - hh * 0.5f) / span);
                }
                catch (Exception) { }
            }
        }

        // ------------------------------------------------------------------ tree title sections

        /// <summary>
        /// Which folds are open, remembered in a small text file ("id=1" lines) in the persistent data folder.
        /// Used by <see cref="TitleTree"/>; plugins use it for their own fold-out lists too.
        /// </summary>
        public sealed class FoldMemory
        {
            readonly string path;
            readonly Dictionary<string, bool> map = new Dictionary<string, bool>();
            bool warned;

            public FoldMemory(string fileName)
            {
                path = string.IsNullOrEmpty(fileName) ? "" : Path.Combine(Application.persistentDataPath, fileName);
                try
                {
                    if (path.Length > 0 && File.Exists(path))
                    {
                        string[] lines = File.ReadAllLines(path);
                        for (int i = 0; i < lines.Length; i++)
                        {
                            int eq = lines[i].IndexOf('=');
                            if (eq > 0) map[lines[i].Substring(0, eq).Trim()] = lines[i].Substring(eq + 1).Trim() == "1";
                        }
                    }
                }
                catch (Exception) { }
            }

            /// <summary>True when the fold is open; defaultOpen when it was never changed.</summary>
            public bool Get(string id, bool defaultOpen)
            {
                bool v;
                return map.TryGetValue(id, out v) ? v : defaultOpen;
            }

            /// <summary>Remembers the state and writes the file (temp file, then replace).</summary>
            public void Set(string id, bool open)
            {
                map[id] = open;
                if (path.Length == 0) return;
                try
                {
                    StringBuilder sb = new StringBuilder();
                    foreach (KeyValuePair<string, bool> kv in map) sb.Append(kv.Key).Append('=').Append(kv.Value ? "1" : "0").Append("\r\n");
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    string tmp = path + ".tmp";
                    File.WriteAllText(tmp, sb.ToString());
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(tmp, path);
                }
                catch (Exception e)
                {
                    if (!warned) { warned = true; Debug.LogWarning("[FoldMemory] could not write " + path + ": " + e.Message); }
                }
            }
        }

        /// <summary>
        /// Turns the rows of a window into fold-out sections: "[+] Title" / "[-] Title" headings, closed unless said otherwise,
        /// the open ones remembered in a small file. Sections are cut out of the existing rows by where they sit: a section
        /// owns every row from its first row down to the first row of the next section. Each section keeps its rows in a
        /// box (Tree_Sec_id) that only moves up and down, so a row keeps its own coordinates and plugin code that places
        /// rows inside a section needs no change. Call <see cref="Refresh"/> after rows appear, disappear or change height
        /// (it also notices by itself a few times a second).
        /// </summary>
        public sealed class TitleTree
        {
            sealed class Sec
            {
                public string id, title, firstRow;
                public bool open, openByDefault;
                public RectTransform hdr, box;
                public Text label;
                public float origin, shown = -1f;
            }

            readonly RectTransform window;
            readonly string tag;
            readonly Font font;
            readonly FoldMemory memory;
            readonly List<Sec> secs = new List<Sec>();
            readonly List<string> skip = new List<string>();
            RectTransform frame;
            bool built;
            float topY = 60f;
            const float Pad = 12f, HdrH = 24f, GapBody = 4f, GapSec = 6f;
            /// <summary>Called after a heading was clicked: id, now open.</summary>
            public Action<string, bool> Toggled { get; set; }

            public TitleTree(RectTransform window, string logTag, string storeFileName, Font font)
            {
                this.window = window;
                tag = logTag;
                memory = new FoldMemory(storeFileName);
                this.font = font;
            }

            /// <summary>Adds a section. firstRow is the name of its first row (found anywhere under the window); the next section starts where its own first row is.</summary>
            public TitleTree Add(string id, string title, string firstRow, bool openByDefault)
            {
                Sec s = new Sec();
                s.id = id; s.title = title; s.firstRow = firstRow; s.openByDefault = openByDefault;
                secs.Add(s);
                return this;
            }

            /// <summary>Rows (by name) that belong to no section and are left where they are, or hidden: old headings the sections replace.</summary>
            public TitleTree Hide(params string[] names)
            {
                for (int i = 0; i < names.Length; i++) skip.Add(names[i]);
                return this;
            }

            public bool IsBuilt { get { return built; } }

            public RectTransform Header(string id) { Sec s = Find(id); return s != null ? s.hdr : null; }
            public RectTransform Box(string id) { Sec s = Find(id); return s != null ? s.box : null; }
            public bool IsOpen(string id) { Sec s = Find(id); return s != null && s.open; }

            Sec Find(string id)
            {
                for (int i = 0; i < secs.Count; i++) if (secs[i].id == id) return secs[i];
                return null;
            }

            public void SetTitle(string id, string title)
            {
                Sec s = Find(id);
                if (s == null) return;
                s.title = title;
                UpdateText(s);
            }

            public void SetOpen(string id, bool open)
            {
                Sec s = Find(id);
                if (s == null || s.open == open) return;
                s.open = open;
                UpdateText(s);
                memory.Set(s.id, open);
                Layout();
            }

            static float TopOf(RectTransform r) { return -r.anchoredPosition.y - (1f - r.pivot.y) * r.sizeDelta.y; }

            public bool Build()
            {
                try
                {
                    if (built) return true;
                    if (window == null || secs.Count == 0) return false;
                    frame = ContentRoot(window);
                    WindowCap cap = window.GetComponent<WindowCap>();
                    topY = cap != null ? cap.opt.HeaderHeight : 60f;
                    float w = frame.rect.width;

                    List<RectTransform> rows = new List<RectTransform>();
                    for (int i = 0; i < frame.childCount; i++)
                    {
                        RectTransform c = frame.GetChild(i) as RectTransform;
                        if (c == null) continue;
                        if (cap == null && StaysOnWindow(window, c, new CapOptions())) continue;
                        if (c.name.StartsWith("Tree_")) continue;
                        if (skip.Contains(c.name) && cap == null && (c.name == "Title" || c.name == "Label_Status")) continue;
                        rows.Add(c);
                    }
                    // hidden rows leave the list for good (old headings the sections replace)
                    for (int i = rows.Count - 1; i >= 0; i--)
                        if (skip.Contains(rows[i].name) && rows[i].name != "Title" && rows[i].name != "Label_Status")
                        {
                            rows[i].gameObject.SetActive(false);
                            rows.RemoveAt(i);
                        }
                    for (int i = 0; i < rows.Count; i++) NormalizeTopLeft(rows[i], frame);

                    // where every section starts
                    float[] bound = new float[secs.Count];
                    float last = float.MinValue;
                    for (int s = 0; s < secs.Count; s++)
                    {
                        RectTransform first = null;
                        for (int i = 0; i < rows.Count && first == null; i++) if (rows[i].name == secs[s].firstRow) first = rows[i];
                        if (first == null)
                        {
                            Transform deep = FindDeep(frame, secs[s].firstRow);
                            first = deep as RectTransform;
                        }
                        if (first == null) { Debug.LogWarning(tag + "title sections: first row '" + secs[s].firstRow + "' of '" + secs[s].id + "' not found, nothing changed"); return false; }
                        bound[s] = s == 0 ? float.MinValue : TopOf(first) - 3f;
                        if (s > 0 && bound[s] <= last) { Debug.LogWarning(tag + "title sections: '" + secs[s].id + "' does not start below the one before, nothing changed"); return false; }
                        last = bound[s];
                    }

                    // read the remembered state
                    for (int s = 0; s < secs.Count; s++) secs[s].open = memory.Get(secs[s].id, secs[s].openByDefault);

                    // boxes and headings
                    for (int s = 0; s < secs.Count; s++)
                    {
                        Sec sec = secs[s];
                        GameObject bgo = new GameObject("Tree_Sec_" + sec.id, typeof(RectTransform));
                        sec.box = (RectTransform)bgo.transform;
                        sec.box.SetParent(frame, false);
                        sec.box.anchorMin = new Vector2(0f, 1f);
                        sec.box.anchorMax = new Vector2(0f, 1f);
                        sec.box.pivot = new Vector2(0f, 1f);
                        sec.box.sizeDelta = new Vector2(w, 0f);
                        sec.box.anchoredPosition = Vector2.zero;
                        sec.hdr = MakeHeader(sec, w);
                    }
                    List<RectTransform>[] own = new List<RectTransform>[secs.Count];
                    for (int s = 0; s < secs.Count; s++) own[s] = new List<RectTransform>();
                    for (int i = 0; i < rows.Count; i++)
                    {
                        float top = TopOf(rows[i]);
                        int at = 0;
                        for (int s = 0; s < secs.Count; s++) if (top >= bound[s]) at = s;
                        own[at].Add(rows[i]);
                    }
                    for (int s = 0; s < secs.Count; s++)
                    {
                        float origin = float.MaxValue, anyOrigin = float.MaxValue;
                        for (int i = 0; i < own[s].Count; i++)
                        {
                            float t = TopOf(own[s][i]);
                            anyOrigin = Mathf.Min(anyOrigin, t);
                            if (own[s][i].gameObject.activeSelf) origin = Mathf.Min(origin, t);
                        }
                        if (origin == float.MaxValue) origin = anyOrigin;
                        if (origin == float.MaxValue) origin = 0f;
                        secs[s].origin = origin;
                        for (int i = 0; i < own[s].Count; i++) own[s][i].SetParent(secs[s].box, false);
                    }

                    TreeRunner run = window.gameObject.GetComponent<TreeRunner>();
                    if (run == null) run = window.gameObject.AddComponent<TreeRunner>();
                    run.tree = this;
                    built = true;
                    Layout();
                    string openList = "";
                    for (int s = 0; s < secs.Count; s++) if (secs[s].open) openList += (openList.Length > 0 ? ", " : "") + secs[s].id;
                    Debug.Log(tag + "title sections: " + secs.Count + " (open: " + (openList.Length > 0 ? openList : "none") + ")");
                    return true;
                }
                catch (Exception e)
                {
                    Debug.LogWarning(tag + "title sections failed: " + e);
                    return false;
                }
            }

            RectTransform MakeHeader(Sec sec, float w)
            {
                GameObject go = new GameObject("Tree_Hdr_" + sec.id, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                RectTransform r = (RectTransform)go.transform;
                r.SetParent(frame, false);
                r.anchorMin = new Vector2(0f, 1f);
                r.anchorMax = new Vector2(0f, 1f);
                r.pivot = new Vector2(0f, 1f);
                r.sizeDelta = new Vector2(w - 2f * Pad, HdrH);
                Image img = go.GetComponent<Image>();
                img.color = new Color(1f, 1f, 1f, 0.09f);
                Button b = go.AddComponent<Button>();
                b.targetGraphic = img;
                ColorBlock cb = b.colors;
                cb.highlightedColor = new Color(1.4f, 1.4f, 1.4f, 1f);
                cb.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
                b.colors = cb;
                Text t = MakeText(go.transform, "", font, 13, FontStyle.Bold);
                t.alignment = TextAnchor.MiddleLeft;
                t.color = Color.white;
                t.horizontalOverflow = HorizontalWrapMode.Wrap;
                t.verticalOverflow = VerticalWrapMode.Truncate;
                t.rectTransform.offsetMin = new Vector2(8f, 0f);
                t.rectTransform.offsetMax = new Vector2(-24f, 0f);
                sec.label = t;
                Sec captured = sec;
                b.onClick.AddListener(delegate { Click(captured); });
                UpdateText(sec);
                return r;
            }

            void UpdateText(Sec s)
            {
                if (s.label != null) s.label.text = (s.open ? "[-] " : "[+] ") + s.title;
            }

            void Click(Sec s)
            {
                try
                {
                    s.open = !s.open;
                    UpdateText(s);
                    memory.Set(s.id, s.open);
                    Layout();
                    if (s.open)
                    {
                        float top = -s.hdr.anchoredPosition.y;
                        ScrollIntoView(window, top, top + HdrH + GapBody + Mathf.Min(Measure(s), 160f));
                    }
                    if (Toggled != null) Toggled(s.id, s.open);
                }
                catch (Exception e) { Debug.LogWarning(tag + "section click: " + e.Message); }
            }

            // height of what a section shows when open: the lowest active row under its box, from the section's top
            float Measure(Sec s)
            {
                float bottom = s.origin;
                for (int i = 0; i < s.box.childCount; i++)
                {
                    RectTransform r = s.box.GetChild(i) as RectTransform;
                    if (r == null || !r.gameObject.activeSelf) continue;
                    float b = TopOf(r) + r.sizeDelta.y;
                    if (b > bottom) bottom = b;
                }
                return bottom - s.origin;
            }

            /// <summary>Lays the headings and the open boxes out again from the top and sets the full height of the window.</summary>
            public void Layout()
            {
                if (!built) return;
                float cursor = topY + 2f;
                float w = frame.rect.width;
                for (int s = 0; s < secs.Count; s++)
                {
                    Sec sec = secs[s];
                    sec.hdr.sizeDelta = new Vector2(w - 2f * Pad, HdrH);
                    sec.hdr.anchoredPosition = new Vector2(Pad, -cursor);
                    cursor += HdrH;
                    if (sec.box.gameObject.activeSelf != sec.open) sec.box.gameObject.SetActive(sec.open);
                    float body = 0f;
                    if (sec.open)
                    {
                        cursor += GapBody;
                        sec.box.anchoredPosition = new Vector2(0f, -(cursor - sec.origin));
                        body = Measure(sec);
                        cursor += body;
                    }
                    sec.shown = sec.open ? body : -1f;
                    cursor += GapSec;
                }
                SetContentHeight(window, cursor + 6f);
            }

            /// <summary>Lays out again when a section changed height (cheap).</summary>
            public void Refresh()
            {
                if (!built) return;
                bool changed = false;
                for (int s = 0; s < secs.Count; s++)
                {
                    if (!secs[s].open) continue;
                    if (Mathf.Abs(Measure(secs[s]) - secs[s].shown) > 0.4f) { changed = true; break; }
                }
                if (changed) Layout();
            }
        }

        // Anchors a row to the top-left of the frame and keeps it where it is.
        static void NormalizeTopLeft(RectTransform rt, RectTransform frame)
        {
            if (rt.anchorMin == new Vector2(0f, 1f) && rt.anchorMax == new Vector2(0f, 1f)) return;
            Vector3[] c = new Vector3[4];
            rt.GetWorldCorners(c);
            Vector3 bl = frame.InverseTransformPoint(c[0]), tr = frame.InverseTransformPoint(c[2]);
            Rect fr = frame.rect;
            float left = bl.x - fr.xMin, top = fr.yMax - tr.y;
            float wd = tr.x - bl.x, ht = tr.y - bl.y;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(wd, ht);
            rt.anchoredPosition = new Vector2(left + rt.pivot.x * wd, -(top + (1f - rt.pivot.y) * ht));
        }

        internal sealed class TreeRunner : MonoBehaviour
        {
            internal TitleTree tree;
            float next;
            bool warned;
            void LateUpdate()
            {
                if (tree == null || Time.unscaledTime < next) return;
                next = Time.unscaledTime + 0.25f;
                try { tree.Refresh(); }
                catch (Exception e) { if (!warned) { warned = true; Debug.LogWarning("[TitleTree] " + e.Message); } }
            }
        }

        // ------------------------------------------------------------------ help chips

        /// <summary>
        /// The "?" chips and their bubble for one window or side panel (put on its root). A chip is a 13 by 13 dark blue
        /// button inside the control, top-right (left of the track for a slider); a click opens a bubble with the text,
        /// the same chip closes it again, and it closes by itself 5 seconds after the pointer left it. Texts are looked up
        /// by the control's GameObject name. <see cref="Report"/> logs "no explanation: ..." for controls without one.
        /// </summary>
        public sealed class HelpChips : MonoBehaviour
        {
            RectTransform root;
            string logTag = "";
            Font font;
            Dictionary<string, string> tips = new Dictionary<string, string>();
            readonly HashSet<string> used = new HashSet<string>();
            readonly List<string> without = new List<string>();
            RectTransform bubble;
            HoverFlag hover;
            Text bubbleText;
            RectTransform bubbleChip, bubbleFor;
            string bubbleKey = "";
            Vector3 chipWas;
            float leftAt = -1f;
            bool warned;
            /// <summary>Controls found by the last <see cref="AddAll"/> (hidden ones and lists rows left out).</summary>
            public int Controls;
            /// <summary>How many of them have a chip.</summary>
            public int WithChip;
            /// <summary>Names of controls that have no chip (no tip written).</summary>
            public List<string> Without { get { return without; } }
            /// <summary>Names to leave out of the count (exact), besides the chrome's own buttons.</summary>
            public readonly List<string> Ignore = new List<string>();

            public static HelpChips Attach(RectTransform root, string logTag, Font font, Dictionary<string, string> tips)
            {
                HelpChips h = root.GetComponent<HelpChips>();
                if (h == null) h = root.gameObject.AddComponent<HelpChips>();
                h.root = root;
                h.logTag = logTag;
                h.font = font;
                h.tips = tips != null ? tips : new Dictionary<string, string>();
                return h;
            }

            static bool IsChromeButton(string n)
            {
                return n == CloseXName || n == UpdateName || n == "Chip" || n == "Help_Close" || n.StartsWith("Cap_");
            }

            /// <summary>Gives every control under the root that has a tip a chip. Call again after controls were added; it never adds a second chip.</summary>
            public int AddAll()
            {
                Controls = 0; WithChip = 0; without.Clear(); used.Clear();
                int added = 0;
                Selectable[] all = root.GetComponentsInChildren<Selectable>(true);
                for (int i = 0; i < all.Length; i++)
                {
                    Selectable s = all[i];
                    if (s is Scrollbar) continue;
                    string n = s.gameObject.name;
                    if (IsChromeButton(n) || Ignore.Contains(n)) continue;
                    if (s.transform.IsChildOf(root) == false) continue;
                    Dropdown owner = s.GetComponentInParent<Dropdown>(true);
                    if (owner != null && owner.gameObject != s.gameObject) continue;
                    if (s.GetComponentInParent<ScrollRect>(true) != null) continue;
                    if (HasChipAbove(s.transform)) continue;
                    if (!s.gameObject.activeSelf) continue;
                    Controls++;
                    string text;
                    bool has = ChipOf(s.transform) != null;
                    if (!has && tips.TryGetValue(n, out text) && !string.IsNullOrEmpty(text)) { Add((RectTransform)s.transform, n); has = true; added++; }
                    if (has) { WithChip++; used.Add(n); }
                    else without.Add(n);
                }
                return added;
            }

            static bool HasChipAbove(Transform t)
            {
                for (Transform p = t.parent; p != null; p = p.parent)
                    if (p.name == "Chip") return true;
                return false;
            }

            static Transform ChipOf(Transform control)
            {
                for (int i = 0; i < control.childCount; i++)
                    if (control.GetChild(i).name == "Chip") return control.GetChild(i);
                return null;
            }

            /// <summary>Adds one chip to a control, with the text under this key (also used by Report).</summary>
            public RectTransform Add(RectTransform control, string key)
            {
                try
                {
                    if (control == null) return null;
                    Transform have = ChipOf(control);
                    if (have != null) return (RectTransform)have;
                    GameObject go = new GameObject("Chip", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
                    RectTransform rt = (RectTransform)go.transform;
                    rt.SetParent(control, false);
                    rt.sizeDelta = new Vector2(13f, 13f);
                    Image img = go.GetComponent<Image>();
                    img.color = new Color(0.22f, 0.30f, 0.55f, 0.95f);
                    Button b = go.GetComponent<Button>();
                    b.targetGraphic = img;
                    ColorBlock cb = b.colors;
                    cb.highlightedColor = new Color(1.3f, 1.3f, 1.5f, 1f);
                    cb.pressedColor = new Color(0.8f, 0.8f, 1f, 1f);
                    b.colors = cb;
                    Text t = MakeText(go.transform, "?", font, 10, FontStyle.Bold);
                    t.color = Color.white;
                    Slider sl = control.GetComponent<Slider>();
                    Dropdown dd = control.GetComponent<Dropdown>();
                    if (sl != null)
                    {
                        rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(1f, 1f);
                        rt.anchoredPosition = new Vector2(-5f, -1f);
                        FitSliderLabel(control);
                    }
                    else
                    {
                        rt.anchorMin = new Vector2(1f, 1f); rt.anchorMax = new Vector2(1f, 1f); rt.pivot = new Vector2(1f, 1f);
                        bool hdr = control.name.StartsWith("Tree_Hdr_");
                        rt.anchoredPosition = new Vector2(hdr ? -6f : (dd != null ? -26f : -2f), hdr ? -(control.rect.height - 13f) * 0.5f : -2f);
                        FitCaption(control, dd != null ? 42f : 17f);
                    }
                    string k = key;
                    RectTransform ctl = control;
                    b.onClick.AddListener(delegate { RaiseWindowOf(rt); Show(k, rt, ctl); });
                    rt.SetAsLastSibling();
                    used.Add(key);
                    return rt;
                }
                catch (Exception e)
                {
                    if (!warned) { warned = true; Debug.LogWarning(logTag + "help chip: " + e.Message); }
                    return null;
                }
            }

            // The caption of a button, box, dropdown or input keeps clear of the chip: narrower, a smaller font if it must
            // (one line, never wrapped).
            static void FitCaption(RectTransform control, float right)
            {
                Text[] texts = control.GetComponentsInChildren<Text>(true);
                for (int i = 0; i < texts.Length; i++)
                {
                    Text t = texts[i];
                    if (t.name == "?" || HasChipAbove(t.transform) || t.name == "Placeholder") continue;
                    RectTransform tr = t.rectTransform;
                    if (!(tr.anchorMin.x == 0f && tr.anchorMax.x == 1f)) continue;
                    if (-tr.offsetMax.x < right) tr.offsetMax = new Vector2(-right, tr.offsetMax.y);
                    if (t.resizeTextForBestFit) continue;
                    t.horizontalOverflow = HorizontalWrapMode.Overflow;
                    float avail = tr.rect.width - 2f;
                    if (avail < 10f) continue;
                    int size = t.fontSize;
                    while (size > 8 && t.preferredWidth > avail)
                    {
                        size--;
                        t.fontSize = size;
                    }
                }
            }

            // The label left of a slider ends before the chip: narrower, wraps or shrinks.
            static void FitSliderLabel(RectTransform slider)
            {
                RectTransform parent = slider.parent as RectTransform;
                if (parent == null) return;
                float sTop = TopOf(slider), sBottom = sTop + slider.sizeDelta.y;
                float sLeft = slider.anchoredPosition.x - slider.pivot.x * slider.sizeDelta.x;
                for (int i = 0; i < parent.childCount; i++)
                {
                    RectTransform r = parent.GetChild(i) as RectTransform;
                    Text t = r != null ? r.GetComponent<Text>() : null;
                    if (t == null || r.name.StartsWith("Value_") || r == slider) continue;
                    float lLeft = r.anchoredPosition.x - r.pivot.x * r.sizeDelta.x;
                    float lTop = TopOf(r), lBottom = lTop + r.sizeDelta.y;
                    if (lLeft >= sLeft || lBottom < sTop || lTop > sBottom) continue;
                    float lRight = lLeft + r.sizeDelta.x;
                    if (lRight < sLeft - 40f) continue;
                    float want = sLeft - 22f - lLeft;
                    if (want < 24f || r.sizeDelta.x <= want) continue;
                    r.sizeDelta = new Vector2(want, r.sizeDelta.y);
                    int max = t.resizeTextForBestFit ? t.resizeTextMaxSize : t.fontSize;
                    t.horizontalOverflow = HorizontalWrapMode.Wrap;
                    t.verticalOverflow = VerticalWrapMode.Truncate;
                    t.resizeTextForBestFit = true;
                    t.resizeTextMaxSize = max;
                    t.resizeTextMinSize = 8;
                }
            }

            static float TopOf(RectTransform r) { return -r.anchoredPosition.y - (1f - r.pivot.y) * r.sizeDelta.y; }

            // ----- the bubble

            void MakeBubble()
            {
                GameObject go = new GameObject("Help_Bubble", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                bubble = (RectTransform)go.transform;
                bubble.SetParent(root, false);
                bubble.anchorMin = new Vector2(0f, 1f); bubble.anchorMax = new Vector2(0f, 1f); bubble.pivot = new Vector2(0f, 1f);
                go.GetComponent<Image>().color = new Color(0.07f, 0.08f, 0.13f, 0.98f);
                hover = go.AddComponent<HoverFlag>();
                bubbleText = MakeText(bubble, "", font, 12, FontStyle.Normal);
                bubbleText.alignment = TextAnchor.UpperLeft;
                bubbleText.color = new Color(0.92f, 0.95f, 1f, 1f);
                bubbleText.horizontalOverflow = HorizontalWrapMode.Wrap;
                bubbleText.verticalOverflow = VerticalWrapMode.Overflow;
                bubbleText.rectTransform.anchorMin = new Vector2(0f, 1f); bubbleText.rectTransform.anchorMax = new Vector2(0f, 1f);
                bubbleText.rectTransform.pivot = new Vector2(0f, 1f);
                bubbleText.rectTransform.anchoredPosition = new Vector2(8f, -6f);
                GameObject x = new GameObject("Help_Close", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
                RectTransform xr = (RectTransform)x.transform;
                xr.SetParent(bubble, false);
                xr.anchorMin = new Vector2(1f, 1f); xr.anchorMax = new Vector2(1f, 1f); xr.pivot = new Vector2(1f, 1f);
                xr.sizeDelta = new Vector2(16f, 16f);
                xr.anchoredPosition = new Vector2(-3f, -3f);
                Image xi = x.GetComponent<Image>();
                xi.color = new Color(0.45f, 0.18f, 0.18f, 1f);
                Button xb = x.GetComponent<Button>();
                xb.targetGraphic = xi;
                xb.onClick.AddListener(delegate { Close(); });
                Text xt = MakeText(xr, "x", font, 11, FontStyle.Bold);
                xt.color = Color.white;
                bubble.gameObject.SetActive(false);
            }

            public void Close()
            {
                if (bubble != null) bubble.gameObject.SetActive(false);
                bubbleKey = "";
                bubbleChip = null;
            }

            void Show(string key, RectTransform chip, RectTransform control)
            {
                try
                {
                    if (bubble == null) MakeBubble();
                    if (bubble.gameObject.activeSelf && bubbleKey == key && bubbleChip == chip) { Close(); return; }
                    string txt;
                    if (!tips.TryGetValue(key, out txt)) txt = "No explanation written yet for " + key + ".";
                    // A chip inside a side panel is explained beside that panel, not beside the window the panel hangs on
                    // (the window's own HelpChips also makes the chips of panels that are its children).
                    RectTransform host = BubbleHost(control, root);
                    if (bubble.parent != host) bubble.SetParent(host, false);
                    bubbleKey = key;
                    bubbleChip = chip;
                    bubbleFor = control;
                    bubbleText.text = txt;
                    const float bw = 320f;
                    RectTransform tr = bubbleText.rectTransform;
                    tr.sizeDelta = new Vector2(bw - 36f, 20f);
                    float th = 0f;
                    try { th = bubbleText.preferredHeight; } catch (Exception) { th = 0f; }
                    if (th < 14f) th = Mathf.Ceil(txt.Length / 46f) * 15f;
                    tr.sizeDelta = new Vector2(bw - 36f, th);
                    float bh = th + 14f;
                    bubble.sizeDelta = new Vector2(bw, bh);

                    Vector3[] cc = new Vector3[4];
                    control.GetWorldCorners(cc);
                    Vector3 a = host.InverseTransformPoint(cc[0]), b = host.InverseTransformPoint(cc[2]);
                    Vector3 cp = host.InverseTransformPoint(chip.position);
                    Rect rr = host.rect;
                    float ctlTop = rr.yMax - b.y, ctlBottom = rr.yMax - a.y, chipX = cp.x - rr.xMin;
                    if (control.GetComponent<Slider>() != null) { ctlTop -= 7f; ctlBottom += 7f; }   // the row it sits in
                    Vector2 spot = BubbleSpot(host, ctlTop, ctlBottom, chipX, bw, bh);
                    bubble.anchoredPosition = spot;
                    bubble.gameObject.SetActive(true);
                    KeepBubbleOnTop(bubble, chip);
                    KeepOnScreen(bubble);
                    CloseOtherBubbles(bubble);
                    chipWas = chip.position;
                    leftAt = Time.unscaledTime;
                }
                catch (Exception e)
                {
                    if (!warned) { warned = true; Debug.LogWarning(logTag + "help bubble: " + e.Message); }
                }
            }

            // Moves the bubble back inside the canvas when the window sits at an edge.
            static void KeepOnScreen(RectTransform bubble)
            {
                Canvas cv = bubble.GetComponentInParent<Canvas>();
                if (cv == null) return;
                RectTransform crt = cv.rootCanvas.transform as RectTransform;
                if (crt == null) return;
                Vector3[] c = new Vector3[4];
                bubble.GetWorldCorners(c);
                Vector3 bl = crt.InverseTransformPoint(c[0]), tr = crt.InverseTransformPoint(c[2]);
                Rect cr = crt.rect;
                float dx = 0f, dy = 0f;
                if (tr.x > cr.xMax - 4f) dx = cr.xMax - 4f - tr.x;
                if (bl.x + dx < cr.xMin + 4f) dx = cr.xMin + 4f - bl.x;
                if (tr.y > cr.yMax - 4f) dy = cr.yMax - 4f - tr.y;
                if (bl.y + dy < cr.yMin + 4f) dy = cr.yMin + 4f - bl.y;
                if (dx != 0f || dy != 0f) bubble.anchoredPosition += new Vector2(dx, dy);
            }

            void Update()
            {
                try
                {
                    if (bubble == null || !bubble.gameObject.activeSelf) return;
                    // the control scrolled or folded away: the bubble goes with it
                    if (bubbleChip == null || !bubbleChip.gameObject.activeInHierarchy || (bubbleChip.position - chipWas).sqrMagnitude > 1f) { Close(); return; }
                    bool inside = hover != null && hover.inside;
                    if (inside) leftAt = -1f;
                    else if (leftAt < 0f) leftAt = Time.unscaledTime;
                    else if (Time.unscaledTime - leftAt > 5f) Close();
                }
                catch (Exception e)
                {
                    if (!warned) { warned = true; Debug.LogWarning(logTag + "help bubble: " + e.Message); }
                }
            }

            /// <summary>Logs "no explanation: ..." (controls without a chip) and "tip keys with no control: ...".</summary>
            public void Report()
            {
                Debug.Log(logTag + "no explanation: " + (without.Count == 0 ? "(none)" : string.Join(", ", without.ToArray())));
                Debug.Log(logTag + "help chips: " + WithChip + " of " + Controls + " controls");
            }

            /// <summary>True when a chip with this tip key was made here.</summary>
            public bool Has(string key) { return used.Contains(key); }
        }

        /// <summary>Logs "tip keys with no control: ..." for texts none of the given roots used (call once after every root was set up). madeLater: keys whose controls are built later (rows of a list).</summary>
        public static void LogUnusedTips(string logTag, Dictionary<string, string> tips, List<HelpChips> roots, string[] madeLater)
        {
            List<string> unused = new List<string>();
            foreach (KeyValuePair<string, string> kv in tips)
            {
                if (madeLater != null && Array.IndexOf(madeLater, kv.Key) >= 0) continue;
                bool any = false;
                for (int i = 0; i < roots.Count && !any; i++) any = roots[i].Has(kv.Key);
                if (!any) unused.Add(kv.Key);
            }
            Debug.Log(logTag + "tip keys with no control: " + (unused.Count == 0 ? "(none)" : string.Join(", ", unused.ToArray())));
        }

        /// <summary>
        /// For a plain popup or panel with a fixed size: makes it at most fullHeight, but never taller than the canvas minus
        /// margin. The top stays where it is. Call it each time the popup opens.
        /// </summary>
        public static void FitToCanvas(RectTransform panel, float fullHeight, float margin)
        {
            RectTransform p = panel.parent as RectTransform;
            float h = fullHeight;
            if (p != null && p.rect.height > 50f) h = Mathf.Min(fullHeight, Mathf.Max(160f, p.rect.height - margin));
            ResizeKeepTop(panel, h, true);
        }

        internal sealed class HoverFlag : MonoBehaviour, UnityEngine.EventSystems.IPointerEnterHandler, UnityEngine.EventSystems.IPointerExitHandler
        {
            internal bool inside;
            public void OnPointerEnter(UnityEngine.EventSystems.PointerEventData e) { inside = true; }
            public void OnPointerExit(UnityEngine.EventSystems.PointerEventData e) { inside = false; }
            void OnDisable() { inside = false; }
        }

        // ------------------------------------------------------------------ side panels

        /// <summary>
        /// Makes a side panel of a window: a child that sits beside the window on whichever side has room on the canvas
        /// (right first), as tall as the window (at least minHeight, never past the canvas minus a margin) and inside the
        /// canvas. Build its contents with anchors that stretch (see <see cref="Stretch"/>) so they follow the height.
        /// It is hidden until the plugin shows it; EnsureCloseX on it does not attach a window placer.
        /// </summary>
        public static RectTransform SidePanel(RectTransform window, string name, float width, float minHeight)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            RectTransform rt = (RectTransform)go.transform;
            rt.SetParent(window, false);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(width, Mathf.Max(minHeight, window.rect.height));
            rt.anchoredPosition = new Vector2(window.rect.width + 8f, 0f);
            Image img = go.GetComponent<Image>();
            Image wimg = window.GetComponent<Image>();
            if (wimg != null) { img.sprite = wimg.sprite; img.type = wimg.type; img.color = wimg.color; }
            else img.color = new Color(0.13f, 0.13f, 0.15f, 0.96f);
            SidePanelFollower f = go.AddComponent<SidePanelFollower>();
            f.window = window;
            f.minHeight = minHeight;
            return rt;
        }

        /// <summary>
        /// Gives a list (a ScrollRect) the same slim visible scroll bar as a capped window: a 6 unit bar at its right edge
        /// that hides while everything fits. The viewport is not narrowed. Safe to call twice. Returns the bar.
        /// </summary>
        public static Scrollbar AddScrollBar(ScrollRect list)
        {
            try
            {
                if (list == null) return null;
                RectTransform host = list.transform as RectTransform;
                Transform have = host.Find("Cap_ScrollBar");
                if (have != null) return have.GetComponent<Scrollbar>();
                GameObject b = new GameObject("Cap_ScrollBar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Scrollbar));
                RectTransform brt = (RectTransform)b.transform;
                brt.SetParent(host, false);
                brt.anchorMin = new Vector2(1f, 0f);
                brt.anchorMax = new Vector2(1f, 1f);
                brt.pivot = new Vector2(1f, 1f);
                brt.offsetMin = new Vector2(-8f, 2f);
                brt.offsetMax = new Vector2(-2f, -2f);
                Image track = b.GetComponent<Image>();
                track.color = new Color(1f, 1f, 1f, 0.10f);
                GameObject h = new GameObject("Handle", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                RectTransform hrt = (RectTransform)h.transform;
                hrt.SetParent(brt, false);
                hrt.anchorMin = Vector2.zero;
                hrt.anchorMax = Vector2.one;
                hrt.offsetMin = Vector2.zero;
                hrt.offsetMax = Vector2.zero;
                Image hi = h.GetComponent<Image>();
                hi.color = new Color(0.78f, 0.82f, 0.9f, 0.55f);
                Scrollbar sb = b.GetComponent<Scrollbar>();
                sb.handleRect = hrt;
                sb.targetGraphic = hi;
                sb.transition = Selectable.Transition.None;
                sb.direction = Scrollbar.Direction.BottomToTop;
                list.verticalScrollbar = sb;
                list.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
                brt.SetAsLastSibling();
                return sb;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PluginChrome] scroll bar failed: " + e.Message);
                return null;
            }
        }

        /// <summary>
        /// Makes a panel that lives next to a window (a popup window of its own, a child of the same canvas) follow it like a
        /// <see cref="SidePanel"/> does: beside the window on the side with room, as tall as the window (at least minHeight),
        /// inside the canvas. The panel can no longer be dragged by itself (turn its own drag component off) and gets no window
        /// placer. Call it before EnsureCloseX on the panel.
        /// </summary>
        public static void FollowWindow(RectTransform panel, RectTransform window, float minHeight)
        {
            if (panel == null || window == null) return;
            SidePanelFollower f = panel.GetComponent<SidePanelFollower>();
            if (f == null) f = panel.gameObject.AddComponent<SidePanelFollower>();
            f.window = window;
            f.minHeight = minHeight;
        }

        // The parent the plugin windows live in: the parent of the highest ancestor that carries a shared X (VNyan keeps the
        // windows in a layer of their own under the canvas), else the canvas itself.
        internal static RectTransform WindowLayer(Transform from, RectTransform crt)
        {
            RectTransform layer = crt;
            for (Transform up = from; up != null && up != crt; up = up.parent)
                if (up.Find(CloseXName) != null && up.parent as RectTransform != null) layer = (RectTransform)up.parent;
            return layer;
        }

        /// <summary>
        /// Opening a "?" bubble closes every other open one in the same window layer, whichever plugin made it (they all carry
        /// the name Help_Bubble or TipBubble). Call it right after a bubble was shown; pass the bubble that stays.
        /// </summary>
        public static void CloseOtherBubbles(Transform keep)
        {
            try
            {
                if (keep == null) return;
                Canvas cv = keep.GetComponentInParent<Canvas>();
                RectTransform crt = cv != null ? cv.rootCanvas.transform as RectTransform : null;
                if (crt == null) return;
                RectTransform layer = WindowLayer(keep, crt);
                // a bubble that was moved up into the window layer has no window above it any more: its parent is the layer
                if (layer == crt && keep.parent != null && keep.parent != crt && keep.parent as RectTransform != null) layer = (RectTransform)keep.parent;
                Transform[] all = layer.GetComponentsInChildren<Transform>(false);
                for (int i = 0; i < all.Length; i++)
                {
                    Transform t = all[i];
                    if (t == keep || (t.name != "Help_Bubble" && t.name != "TipBubble")) continue;
                    t.gameObject.SetActive(false);
                }
            }
            catch (Exception e)
            {
                if (!closeBubblesWarned) { closeBubblesWarned = true; Debug.LogWarning("[PluginChrome] closing other bubbles failed: " + e.Message); }
            }
        }
        static bool closeBubblesWarned;

        /// <summary>
        /// Pressing a "?" chip brings the window (or popup) it sits in to the front of the window layer.
        /// </summary>
        public static void RaiseWindowOf(Transform chip)
        {
            try
            {
                if (chip == null) return;
                Canvas cv = chip.GetComponentInParent<Canvas>();
                RectTransform crt = cv != null ? cv.rootCanvas.transform as RectTransform : null;
                if (crt == null) return;
                RectTransform layer = WindowLayer(chip, crt);
                Transform w = chip;
                while (w != null && w.parent != layer) w = w.parent;
                if (w != null && w.GetSiblingIndex() != layer.childCount - 1) w.SetAsLastSibling();
            }
            catch (Exception e)
            {
                if (!raiseWarned) { raiseWarned = true; Debug.LogWarning("[PluginChrome] raising a window failed: " + e.Message); }
            }
        }
        static bool raiseWarned;

        /// <summary>
        /// For a "?" bubble that is open: raises the window of the chip, then moves the bubble up into the window layer as its
        /// last child, so it is drawn on top of every window and panel, and keeps it where it is on the screen. It closes
        /// itself when its chip is no longer shown (the window or panel closed) or has moved (scrolled, dragged). A plugin that
        /// keeps one bubble object puts it back under its own parent each time it opens (SetParent(parent, false)).
        /// </summary>
        public static void KeepBubbleOnTop(RectTransform bubble, Transform chip)
        {
            try
            {
                if (bubble == null || chip == null) return;
                Canvas cv = chip.GetComponentInParent<Canvas>();
                RectTransform crt = cv != null ? cv.rootCanvas.transform as RectTransform : null;
                if (crt == null) return;
                RectTransform layer = WindowLayer(chip, crt);
                RaiseWindowOf(chip);
                if (bubble.parent != layer) bubble.SetParent(layer, true);
                bubble.SetAsLastSibling();
                BubbleOwner o = bubble.GetComponent<BubbleOwner>();
                if (o == null) o = bubble.gameObject.AddComponent<BubbleOwner>();
                o.Follow(chip);
            }
            catch (Exception e)
            {
                if (!topWarned) { topWarned = true; Debug.LogWarning("[PluginChrome] keeping a bubble on top failed: " + e.Message); }
            }
        }
        static bool topWarned;

        // Closes the bubble it sits on when its chip is hidden (the window or panel closed), or moved away; keeps it the last child
        // of the window layer while it is open.
        internal sealed class BubbleOwner : MonoBehaviour
        {
            Transform chip;
            Vector3 chipAt;
            bool warned;

            internal void Follow(Transform c) { chip = c; chipAt = c.position; }

            void Update()
            {
                try
                {
                    if (chip == null || !chip.gameObject.activeInHierarchy || (chip.position - chipAt).sqrMagnitude > 1f)
                        gameObject.SetActive(false);
                }
                catch (Exception e)
                {
                    if (!warned) { warned = true; Debug.LogWarning("[PluginChrome] bubble owner: " + e.Message); }
                }
            }

            // A window that is raised later (the window placer raises it when a control in it is selected, which a press on
            // the chip does) goes above the bubble: the bubble takes the top place again.
            void LateUpdate()
            {
                try
                {
                    Transform p = transform.parent;
                    if (p != null && transform.GetSiblingIndex() != p.childCount - 1) transform.SetAsLastSibling();
                }
                catch (Exception e)
                {
                    if (!warned) { warned = true; Debug.LogWarning("[PluginChrome] bubble owner: " + e.Message); }
                }
            }
        }

        // The window or side panel a control sits in: the nearest side panel above it, else the window (the child of the
        // canvas), else the given fallback. "?" bubbles open beside this rectangle.
        internal static RectTransform BubbleHost(RectTransform control, RectTransform fallback)
        {
            RectTransform crt = null;
            try
            {
                Canvas cv = control.GetComponentInParent<Canvas>();
                crt = cv != null ? cv.rootCanvas.transform as RectTransform : null;
            }
            catch (Exception) { }
            RectTransform window = null, child = null;
            for (Transform t = control; t != null && t != crt; t = t.parent)
            {
                RectTransform r = t as RectTransform;
                if (r == null) continue;
                if (t.GetComponent<SidePanelFollower>() != null) return r;
                if (r == fallback) return r;
                if (t.Find(CloseXName) != null) window = r;   // the highest one is the window
                if (crt != null && t.parent == crt) child = r;
            }
            if (window != null) return window;
            return fallback != null ? fallback : child;
        }

        /// <summary>
        /// For a plugin with its own "?" bubble (Soft Body Suite, Soft Dent): where a bubble of bw by bh should open for the
        /// chip of a control. Beside the window or side panel the control is in (right, else left, level with the control)
        /// when the canvas has room and no other plugin window is there; else below the control row, else above it; never
        /// over the control. <paramref name="window"/> is the window the control is in (a side panel above the control
        /// counts instead); null finds it from the shared X. Returns the world position of the bubble's top-left corner
        /// (convert it into the bubble's own parent with InverseTransformPoint), or false when nothing could be worked
        /// out (keep the old placement).
        /// </summary>
        public static bool BubblePlace(RectTransform chip, RectTransform control, RectTransform window, float bw, float bh, out Vector3 topLeftWorld)
        {
            topLeftWorld = Vector3.zero;
            try
            {
                if (chip == null || control == null) return false;
                RectTransform host = BubbleHost(control, window);
                if (host == null) return false;
                Vector3[] cc = new Vector3[4];
                control.GetWorldCorners(cc);
                Vector3 a = host.InverseTransformPoint(cc[0]), b = host.InverseTransformPoint(cc[2]);
                Vector3 cp = host.InverseTransformPoint(chip.position);
                Rect rr = host.rect;
                float ctlTop = rr.yMax - Mathf.Max(a.y, b.y), ctlBottom = rr.yMax - Mathf.Min(a.y, b.y), chipX = cp.x - rr.xMin;
                if (control.GetComponent<Slider>() != null) { ctlTop -= 7f; ctlBottom += 7f; }
                Vector2 spot = BubbleSpot(host, ctlTop, ctlBottom, chipX, bw, bh);
                topLeftWorld = host.TransformPoint(new Vector3(rr.xMin + spot.x, rr.yMax + spot.y, 0f));
                return true;
            }
            catch (Exception e)
            {
                if (!bubblePlaceWarned) { bubblePlaceWarned = true; Debug.LogWarning("[PluginChrome] bubble placement failed: " + e.Message); }
                return false;
            }
        }
        static bool bubblePlaceWarned, bubbleSpotWarned;

        // The spot for a "?" bubble of bw by bh, in the root's own top-left based coordinates (anchored position, y negative
        // downwards). First choice: beside the root (right, else left) where no other plugin window or panel is and the
        // canvas has room, level with the control. Else below the control, else above it, else wherever it fits.
        internal static Vector2 BubbleSpot(RectTransform root, float ctlTop, float ctlBottom, float chipX, float bw, float bh)
        {
            Rect rr = root.rect;
            try
            {
                Canvas cv = root.GetComponentInParent<Canvas>();
                RectTransform crt = cv != null ? cv.rootCanvas.transform as RectTransform : null;
                if (crt != null)
                {
                    List<Rect> others = new List<Rect>();
                    // The plugin windows are siblings under one parent (VNyan puts them in a layer of its own, not
                    // directly under the canvas): the parent of the highest ancestor of the root that has a shared X.
                    RectTransform layer = WindowLayer(root, crt);
                    for (int i = 0; i < layer.childCount; i++)
                    {
                        RectTransform c = layer.GetChild(i) as RectTransform;
                        if (c == null || !c.gameObject.activeInHierarchy || c.Find(CloseXName) == null) continue;
                        if (c != root) others.Add(CanvasRect(crt, c));
                        SidePanelFollower[] kids = c.GetComponentsInChildren<SidePanelFollower>(false);
                        for (int k = 0; k < kids.Length; k++)
                            if ((RectTransform)kids[k].transform != root) others.Add(CanvasRect(crt, (RectTransform)kids[k].transform));
                    }
                    float by = Mathf.Clamp(ctlTop, 4f, Mathf.Max(4f, rr.height - bh - 4f));
                    // beside the root first; when a neighbour (the window, another panel) is there, beside the whole row of
                    // windows and panels that touch it
                    float[] bxs = new float[4];
                    bxs[0] = rr.width + 6f;
                    bxs[1] = -(bw + 6f);
                    bxs[2] = bxs[0]; bxs[3] = bxs[1];
                    Rect self = CanvasRect(crt, root);
                    float cx0 = self.xMin, cx1 = self.xMax;
                    bool grew = true;
                    bool[] joined = new bool[others.Count];
                    while (grew)
                    {
                        grew = false;
                        for (int k = 0; k < others.Count; k++)
                        {
                            Rect o = others[k];
                            if (joined[k] || o.yMin >= self.yMax || o.yMax <= self.yMin || o.xMin > cx1 + 24f || o.xMax < cx0 - 24f) continue;
                            joined[k] = true; grew = true;
                            cx0 = Mathf.Min(cx0, o.xMin); cx1 = Mathf.Max(cx1, o.xMax);
                        }
                    }
                    if (cx1 > self.xMax + 0.5f || cx0 < self.xMin - 0.5f)
                    {
                        float kx = root.lossyScale.x > 0.0001f ? crt.lossyScale.x / root.lossyScale.x : 1f;
                        bxs[2] = rr.width + 6f + (cx1 - self.xMax) * kx;
                        bxs[3] = -(bw + 6f) - (self.xMin - cx0) * kx;
                    }
                    Rect cr = crt.rect;
                    for (int side = 0; side < 4; side++)
                    {
                        float bx = bxs[side];
                        Vector3 a = crt.InverseTransformPoint(root.TransformPoint(new Vector3(rr.xMin + bx, rr.yMax - by - bh, 0f)));
                        Vector3 z = crt.InverseTransformPoint(root.TransformPoint(new Vector3(rr.xMin + bx + bw, rr.yMax - by, 0f)));
                        Rect cand = Rect.MinMaxRect(a.x, a.y, z.x, z.y);
                        if (cand.xMin < cr.xMin + 2f || cand.xMax > cr.xMax - 2f || cand.yMin < cr.yMin + 2f || cand.yMax > cr.yMax - 2f) continue;
                        bool hit = false;
                        for (int k = 0; k < others.Count && !hit; k++) hit = cand.Overlaps(others[k]);
                        if (!hit) return new Vector2(bx, -by);
                    }
                }
            }
            catch (Exception e)
            {
                if (!bubbleSpotWarned) { bubbleSpotWarned = true; Debug.LogWarning("[PluginChrome] bubble spot: " + e.Message); }
            }
            float x = Mathf.Clamp(chipX - bw + 20f, 4f, Mathf.Max(4f, rr.width - bw - 4f));
            float y = ctlBottom + 4f;
            if (y + bh > rr.height - 4f)
            {
                y = ctlTop - bh - 4f;
                if (y < 4f) y = Mathf.Max(4f, rr.height - bh - 4f);
            }
            return new Vector2(x, -y);
        }

        static Rect CanvasRect(RectTransform crt, RectTransform r)
        {
            Vector3[] c = new Vector3[4];
            r.GetWorldCorners(c);
            Vector3 a = crt.InverseTransformPoint(c[0]), b = crt.InverseTransformPoint(c[2]);
            return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        }

        /// <summary>Anchors a child so it stretches with its parent: distances in pixels from each edge.</summary>
        public static void Stretch(RectTransform rt, float left, float top, float right, float bottom)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0f, 1f);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        internal sealed class SidePanelFollower : MonoBehaviour
        {
            internal RectTransform window;
            internal float minHeight = 300f;
            const float Gap = 8f, Margin = 12f;

            // Every shown panel, oldest first by order. Panels of one window never overlap: the first one takes the right
            // side (else the left), the next one the free side, then further out on a side that has room; when there is no
            // room at all the older panels are closed so the newer one can open.
            static readonly List<SidePanelFollower> All = new List<SidePanelFollower>();
            static readonly List<SidePanelFollower> Group = new List<SidePanelFollower>();
            static int seq;
            int order;
            bool warned;

            void OnEnable()
            {
                if (!All.Contains(this)) All.Add(this);
                order = ++seq;
                Place();
            }

            void OnDisable() { All.Remove(this); }
            void LateUpdate() { Place(); }

            // 1 right of the window or of the panels already on that side, -1 left, 0 no room on either side.
            static int PickSide(Rect cr, float w, float rEdge, float lEdge, int rN, int lN)
            {
                bool fitsR = cr.xMax - Margin - rEdge - Gap >= w;
                bool fitsL = lEdge - Gap - (cr.xMin + Margin) >= w;
                if (rN == 0 && fitsR) return 1;
                if (lN == 0 && fitsL) return -1;
                if (fitsR) return 1;
                if (fitsL) return -1;
                return 0;
            }

            void Place()
            {
                try { PlaceNow(); }
                catch (Exception e)
                {
                    if (!warned) { warned = true; Debug.LogWarning("[PluginChrome] side panel placement failed: " + e.Message); }
                }
            }

            void PlaceNow()
            {
                if (window == null) return;
                RectTransform self = (RectTransform)transform;
                RectTransform canvas = window.parent as RectTransform;
                if (canvas == null || canvas.rect.height < 50f) return;
                Rect cr = canvas.rect;
                float wh = window.rect.height, ww = window.rect.width;
                // the window in canvas space
                float wLeft = window.localPosition.x - window.pivot.x * ww;
                float wRight = wLeft + ww;
                float wTop = window.localPosition.y + (1f - window.pivot.y) * wh;
                float maxH = Mathf.Max(200f, cr.height - 2f * Margin);
                float h = Mathf.Min(maxH, Mathf.Max(minHeight, wh));
                float w = self.rect.width;
                float x = PlaceX(self, cr, wLeft, wRight);
                if (!isActiveAndEnabled) return;   // closed to make room for a newer panel
                float top = Mathf.Min(wTop, cr.yMax - Margin);
                if (top - h < cr.yMin + Margin) top = cr.yMin + Margin + h;
                top = Mathf.Min(top, cr.yMax - Margin);
                if (Mathf.Abs(self.rect.height - h) > 0.01f) self.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, h);
                if (self.parent == window)
                    // back into the window's own space (its top-left is the anchor)
                    self.anchoredPosition = new Vector2(x - wLeft, top - wTop);
                else
                {
                    // a popup window of its own on the same canvas
                    Vector3 lp = self.localPosition;
                    lp.x = x + self.pivot.x * w;
                    lp.y = top - (1f - self.pivot.y) * h;
                    self.localPosition = lp;
                }
            }

            // The left edge of this panel in canvas space.
            float PlaceX(RectTransform self, Rect cr, float wLeft, float wRight)
            {
                Group.Clear();
                for (int i = 0; i < All.Count; i++)
                {
                    SidePanelFollower f = All[i];
                    if (f == null || f.window != window || !f.isActiveAndEnabled) continue;
                    int at = Group.Count;
                    while (at > 0 && Group[at - 1].order > f.order) at--;
                    Group.Insert(at, f);
                }
                if (!Group.Contains(this)) Group.Add(this);
                float rEdge = wRight, lEdge = wLeft, mine = float.NaN;
                int rN = 0, lN = 0;
                for (int k = 0; k < Group.Count; k++)
                {
                    SidePanelFollower f = Group[k];
                    float pw = ((RectTransform)f.transform).rect.width;
                    int side = PickSide(cr, pw, rEdge, lEdge, rN, lN);
                    if (side == 0 && k > 0 && PickSide(cr, pw, wRight, wLeft, 0, 0) != 0)
                    {
                        // it would fit beside the window alone: the older panels make room
                        for (int j = 0; j < k; j++)
                        {
                            if (Group[j] == null || !Group[j].gameObject.activeSelf) continue;
                            Debug.Log("[PluginChrome] side panel '" + Group[j].name + "' closed: no room beside the window for '" + f.name + "'");
                            Group[j].gameObject.SetActive(false);
                        }
                        rEdge = wRight; lEdge = wLeft; rN = 0; lN = 0;
                        side = PickSide(cr, pw, rEdge, lEdge, rN, lN);
                    }
                    float x;
                    if (side == 1) { x = rEdge + Gap; rEdge = x + pw; rN++; }
                    else if (side == -1) { x = lEdge - Gap - pw; lEdge = x; lN++; }
                    else
                    {
                        // no room on either side of a window this wide: pushed inside the canvas
                        float roomR = cr.xMax - wRight, roomL = wLeft - cr.xMin;
                        x = roomR >= roomL ? wRight + Gap : wLeft - Gap - pw;
                        x = Mathf.Clamp(x, cr.xMin + Margin, Mathf.Max(cr.xMin + Margin, cr.xMax - Margin - pw));
                    }
                    if (f == this) mine = x;
                }
                Group.Clear();
                if (float.IsNaN(mine)) return wRight + Gap;
                return mine;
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
                // a side panel made with PluginChrome.SidePanel (or any panel inside a capped window) follows its window
                if (window.GetComponent<PluginChrome.SidePanelFollower>() != null) return;
                if (parent.GetComponent<WindowPlacer>() != null || parent.GetComponent<PluginChrome.WindowCap>() != null) return;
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
                // a window that opens comes to the front, whatever order the windows were made in
                Raise();
                FixDropdowns();
            }
            catch (Exception e) { Warn(e); }
        }

        // Alone: the middle of the canvas. Otherwise the spot beside the open windows (and the side panels hanging on them)
        // that is free and closest to the window on top, so a new window never opens under another one. When the canvas
        // has no free area left it cascades: one step down and right of the top left corner of the window that is on top;
        // past the canvas edge it starts again at the canvas top left.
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
            Vector2 half = HalfSize(self);
            Rect pr = parent.rect;
            try
            {
                Vector2 beside;
                if (BesideSpot(open, top, half, parent, out beside)) { how = "free spot beside " + top.name; return beside; }
            }
            catch (Exception e) { Debug.LogWarning("[WindowPlacer] free spot search failed: " + e.Message); }
            how = "free spot";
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

        // A place on the canvas where a window of this size touches no open window and no side panel of one: the nearest
        // to the window on top, among the spots right, left, below and above every taken area and the canvas corners.
        static bool BesideSpot(List<RectTransform> open, RectTransform top, Vector2 half, RectTransform parent, out Vector2 offset)
        {
            offset = Vector2.zero;
            const float Gap = 10f;
            Rect pr = parent.rect;
            float w = 2f * half.x, h = 2f * half.y;
            if (w > pr.width - 2f * Margin || h > pr.height - 2f * Margin) return false;
            List<Rect> taken = new List<Rect>();
            for (int i = 0; i < open.Count; i++)
            {
                taken.Add(RectIn(parent, open[i]));
                PluginChrome.SidePanelFollower[] panels = open[i].GetComponentsInChildren<PluginChrome.SidePanelFollower>(false);
                for (int k = 0; k < panels.Length; k++)
                    if (panels[k].transform != open[i]) taken.Add(RectIn(parent, (RectTransform)panels[k].transform));
            }
            List<Vector2> spots = new List<Vector2>();   // top left corners
            for (int i = 0; i < taken.Count; i++)
            {
                Rect t = taken[i];
                spots.Add(new Vector2(t.xMax + Gap, t.yMax));
                spots.Add(new Vector2(t.xMin - Gap - w, t.yMax));
                spots.Add(new Vector2(t.xMin, t.yMin - Gap));
                spots.Add(new Vector2(t.xMin, t.yMax + Gap + h));
            }
            spots.Add(new Vector2(pr.xMin + Wrap, pr.yMax - Wrap));
            spots.Add(new Vector2(pr.xMax - Wrap - w, pr.yMax - Wrap));
            spots.Add(new Vector2(pr.xMin + Wrap, pr.yMin + Wrap + h));
            spots.Add(new Vector2(pr.xMax - Wrap - w, pr.yMin + Wrap + h));
            Vector2 near = Centre(top);
            float best = float.MaxValue;
            for (int i = 0; i < spots.Count; i++)
            {
                float x = Mathf.Clamp(spots[i].x, pr.xMin + Margin, pr.xMax - Margin - w);
                float y = Mathf.Clamp(spots[i].y, pr.yMin + Margin + h, pr.yMax - Margin);
                Rect cand = new Rect(x, y - h, w, h);
                bool hit = false;
                for (int k = 0; k < taken.Count && !hit; k++) hit = cand.Overlaps(taken[k]);
                if (hit) continue;
                Vector2 centre = new Vector2(x + half.x, y - half.y);
                float d = (centre - near).sqrMagnitude;
                if (d < best) { best = d; offset = centre - (Vector2)pr.center; }
            }
            return best < float.MaxValue;
        }

        // The rectangle of a window or panel in the parent's local space (any depth below it).
        static Rect RectIn(RectTransform parent, RectTransform r)
        {
            Vector3[] c = new Vector3[4];
            r.GetWorldCorners(c);
            Vector3 a = parent.InverseTransformPoint(c[0]), b = parent.InverseTransformPoint(c[2]);
            return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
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
        // hangs over the bottom or a side (parked half out of the way) is left where it is, but never
        // over the top. A window larger than the canvas is pinned to its top left, so the title stays in reach.
        void ClampNow()
        {
            RectTransform rt = (RectTransform)transform;
            RectTransform parent = rt.parent as RectTransform;
            if (parent == null) return;
            Rect pr = parent.rect;
            if (pr.width < 50f || pr.height < 50f) return;
            // the title bar always stays in reach: a window whose top edge is above the canvas comes down
            // (a spot saved while the window was shorter can put a taller window's top out of sight)
            {
                Vector2 hs0 = HalfSize(rt), c0 = Centre(rt);
                float over = c0.y + hs0.y - (pr.yMax - Margin);
                if (over > 0.01f) SetCentre(rt, parent, new Vector2(c0.x, c0.y - over) - (Vector2)pr.center);
            }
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
