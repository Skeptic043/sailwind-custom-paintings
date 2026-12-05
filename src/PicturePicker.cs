using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace CustomPaintings
{
    // The picture menu: a paper page in front of the player, built from the game's own menu
    // panel, buttons and font and placed the way the pause menu is. It browses one folder at a
    // time (subfolders first), pages through 20 entries, searches the open folder and sets how
    // the picture sits in its frame. It is inactive, and costs nothing, while closed.
    // The page finds the button under the cursor itself, from the screen position and the page's
    // fixed place in front of the camera. The game's menu pointer raycasts physics colliders in
    // FixedUpdate, which drifts off the buttons while the boat heels, so the page keeps it out.
    internal sealed class PicturePicker : MonoBehaviour
    {
        private const float MaxButtonText = .0125f;
        private const int Columns = 5, Rows = 4, PerPage = Columns * Rows;
        private const float CellPitch = 1.0f, ThumbWidth = .88f, ThumbHeight = .44f;
        // The parchment size in page units. The page is scaled to the camera view when it opens.
        private const float PaperWidth = 6.2f, PaperHeight = 4.4f, PaperScreenHeight = 1.07f, PaperScreenWidth = 1.05f;
        // The parchment's visible sheet is about 85% of its mesh outline, so these place the sheet
        // itself at about 90% of the view height.
        // Camera to page distance: the holder is 1.3 ahead and the page 2.4 further at half scale.
        private const float PageDistance = 1.3f + 2.4f * .5f;
        // Buttons and thumbnails sit this far in front of the page plane, in page units.
        private const float TargetDepth = .035f;
        // Reopening within this many real seconds returns to the same folder, page, search and mode.
        private const float RememberSeconds = 300f;
        private static readonly float[] RowY = { .86f, .24f, -.38f, -1.00f };
        private static readonly Color Ink = new Color(.06f, .035f, .02f, 1f);
        private static readonly Color MutedInk = new Color(.27f, .21f, .17f, 1f);
        private static readonly Color MarkInk = new Color(.45f, .08f, .03f, 1f);
        private static readonly Color Placeholder = new Color(.85f, .80f, .70f, 1f);
        private static readonly Color ExcludedTint = new Color(.45f, .42f, .38f, 1f);
        private static readonly FieldInfo ChoiceUiField = AccessTools.Field(typeof(StartMenu), "chooseIslandUI");
        private static readonly string[] Swatches =
            { "#000000", "#FFFFFF", "#E8DCC0", "#7A7A7A", "#2B2B2B", "#1F2F4A", "#5A1E1E", "#3E2A1A" };

        private sealed class Cell
        {
            public MenuButton Folder;
            public MenuButton Thumb;
            public Material ThumbMaterial;
            public TextMesh Caption, Status;
            public LibraryEntry Entry;
            public bool HasEntry, WaitingForThumbnail, Excluded;
        }

        private GameObject holder;
        private Transform root;
        private GameObject buttonTemplate;
        private TextMesh titleTemplate;
        private TextMesh fontTemplate;
        private Camera uiCamera;
        private Shader flatShader;
        private Material flatFallback;
        private readonly List<Material> ownedMaterials = new List<Material>();
        private readonly Dictionary<MenuButton, float> buttonWidths = new Dictionary<MenuButton, float>();
        private readonly Cell[] cells = new Cell[PerPage];
        private readonly List<MenuButton> targets = new List<MenuButton>();
        private MenuButton hovered;
        private TextMesh titleText, pathText, pageText, messageText, borderLabel;
        private MenuButton backButton, searchButton, clearButton, previousButton, nextButton, rotateButton, randomButton, excludeButton, intervalButton, filterButton;
        private MenuButton[] modeButtons;
        private MenuButton[] swatchButtons;

        private PaintingPicture target;
        private List<string> roots = new List<string>();
        private int rootIndex = -1;
        private string folder;
        private List<LibraryEntry> listing = new List<LibraryEntry>();
        private List<LibraryEntry> shown = new List<LibraryEntry>();
        private string problem;
        private string query = "";
        private bool searchFocused;
        private int page;
        private FitMode mode;
        private string background;
        private int rotation;
        private PictureFilter filter;
        // Clicking a folder or picture includes or excludes it from random picks instead of opening or choosing it.
        private bool excluding;
        // Typing a painting's own interval, in minutes.
        private bool intervalFocused;
        private string intervalText = "";
        private float closedAt = float.NegativeInfinity;
        private PaintingPicture lastPainting;
        private string shownPath;
        private readonly List<string> wanted = new List<string>();

        internal static PicturePicker Instance { get; private set; }
        public bool IsOpen => enabled;
        public bool Typing => enabled && (searchFocused || intervalFocused);

        private void Awake()
        {
            Instance = this;
            enabled = false;
        }

        public void Open(PaintingPicture painting)
        {
            if (!EnsureBuilt()) return;
            target = painting;
            mode = painting.Mode;
            background = painting.Background;
            rotation = painting.Rotation;
            filter = painting.Filter;
            var configured = PictureLibrary.ParseFolders(Plugin.PictureFolders);
            // Screenshots are listed once the first one exists.
            string screenshots = Plugin.ScreenshotFolder;
            if (Directory.Exists(screenshots) && !configured.Exists(path => PictureLibrary.SamePath(path, screenshots))) configured.Add(screenshots);
            if (!SameFolders(configured, roots) || Time.unscaledTime - closedAt > RememberSeconds)
            {
                roots = configured;
                rootIndex = -1;
                folder = null;
                page = 0;
                query = "";
                excluding = false;
            }
            // Exclude mode belongs to the painting it was turned on for.
            if (painting != lastPainting) excluding = false;
            lastPainting = painting;
            // A random painting opens at the folder it picks from, so it is clear random is on.
            int sourceRoot = painting.IsRandom ? roots.FindIndex(path => PictureLibrary.IsWithin(painting.Source, path)) : -1;
            if (sourceRoot >= 0 && Directory.Exists(painting.Source) && !PictureLibrary.SamePath(folder, painting.Source))
            {
                rootIndex = sourceRoot;
                folder = painting.Source;
                page = 0;
                query = "";
            }
            // The last folder is reopened while it still exists inside its configured folder.
            if (rootIndex >= 0 && !Inside(folder, roots[rootIndex])) folder = roots[rootIndex];
            searchFocused = false;
            intervalFocused = false;
            LoadListing(keepPage: true);

            // The pause menu's placement (StartMenu.MoveMenuToPlayer), at its scale.
            bool vr = Settings.VRLookEnabled && Refs.observerMirror != null;
            var anchor = vr ? Refs.observerMirror.transform : Camera.main != null ? Camera.main.transform : null;
            holder.transform.SetParent(anchor, false);
            holder.transform.localPosition = vr ? new Vector3(0f, 0f, 1.3f) : new Vector3(0f, -1.1f, 1.3f);
            holder.transform.localRotation = Quaternion.identity;
            holder.transform.localScale = Vector3.one * .5f;
            // Level with the eye, and as large as the view allows, so any field of view or
            // aspect ratio shows the whole parchment.
            root.localPosition = new Vector3(0f, vr ? 0f : 2.2f, 2.4f);
            var view = uiCamera != null ? uiCamera : Camera.main;
            float fov = view != null ? view.fieldOfView : 60f, aspect = view != null ? view.aspect : 16f / 9f;
            float visibleHeight = 2f * PageDistance * Mathf.Tan(fov * .5f * Mathf.Deg2Rad);
            float fit = Mathf.Min(PaperScreenHeight * visibleHeight / (PaperHeight * .5f),
                PaperScreenWidth * visibleHeight * aspect / (PaperWidth * .5f));
            root.localScale = Vector3.one * fit;
            holder.SetActive(true);
            MouseLook.ToggleMouseLookAndCursor(false);
            Refs.SetPlayerControl(false);
            // As in the pause menu, this stops the menu pointer from dropping a held item when a
            // button is clicked.
            GameState.wasInSettingsMenu = true;
            enabled = true;
            Refresh();
        }

        public void Close()
        {
            if (!enabled) return;
            enabled = false;
            target = null;
            searchFocused = false;
            intervalFocused = false;
            closedAt = Time.unscaledTime;
            if (hovered != null) hovered.Hovered = false;
            hovered = null;
            if (holder != null) holder.SetActive(false);
            PictureTextures.Instance?.ClearThumbnails();
            StartCoroutine(ReturnControl());
        }

        // The click that closed the menu is still down. Sailwind's pointer would take its press as a
        // click on the painting and pick it up, and its release as dropping or throwing a held one,
        // so control returns once the button is up, a frame after its release.
        private IEnumerator ReturnControl()
        {
            do yield return null;
            while (Input.GetMouseButton(0) || GameInput.GetKey(InputName.PickUp));
            yield return null;
            // Reopened meanwhile.
            if (enabled) yield break;
            MouseLook.ToggleMouseLookAndCursor(true);
            Refs.SetPlayerControl(true);
            yield return new WaitForEndOfFrame();
            if (!enabled) GameState.wasInSettingsMenu = false;
        }

        public void Blur()
        {
            if (intervalFocused) CommitInterval();
            searchFocused = false;
            Refresh();
        }

        private void Update()
        {
            // The painting was destroyed, for example by loading a save.
            if (target == null || GameState.currentlyLoading || holder == null) { Close(); return; }
            if (searchFocused) ReadSearchInput();
            else if (intervalFocused) ReadIntervalInput();
            // A random pick arrives after the folder has been listed.
            if (!PictureLibrary.SamePath(shownPath, target.Path) || (target.Path != null && target.Rotation != rotation)) Refresh();
            float wheel = Input.GetAxis("Mouse ScrollWheel");
            if (wheel > 0f) ChangePage(-1);
            else if (wheel < 0f) ChangePage(1);
            // Thumbnails arrive over several frames.
            foreach (var cell in cells)
                if (cell.WaitingForThumbnail) ShowThumbnail(cell);
            Point();
        }

        // Hover and click, as the native menu pointer does them, with its sounds.
        private void Point()
        {
            var next = ButtonUnderPointer();
            if (next != hovered)
            {
                if (hovered != null) hovered.Hovered = false;
                hovered = next;
                if (next != null)
                {
                    next.Hovered = true;
                    var sounds = UISoundPlayer.instance;
                    if (sounds != null) sounds.PlayUISound(UISounds.buttonHover, .6f, 1f);
                }
            }
            if (next == null || !(Input.GetMouseButtonDown(0) || GameInput.GetKeyDown(InputName.PickUp))) return;
            // Clicking anything else ends typing in the search or interval field.
            if (next != searchButton) searchFocused = false;
            if (next != intervalButton && intervalFocused) CommitInterval();
            var clickSounds = UISoundPlayer.instance;
            if (clickSounds != null) clickSounds.PlayUIClickSound();
            next.OnActivate();
        }

        private MenuButton ButtonUnderPointer()
        {
            var view = uiCamera != null ? uiCamera : Camera.main;
            if (view == null) return null;
            Vector3 screen = Input.mousePosition;
            // A controller moves the native on-screen pointer instead of the mouse.
            var mouse = MouseButtonPointer.instance;
            if (mouse != null && mouse.controllerPointer != null && mouse.controllerPointer.gameObject.activeInHierarchy)
                screen = view.WorldToScreenPoint(mouse.controllerPointer.position);
            var ray = view.ScreenPointToRay(screen);
            Vector3 near = root.InverseTransformPoint(ray.origin), far = root.InverseTransformPoint(ray.origin + ray.direction);
            if (far.z - near.z <= 1e-5f) return null;
            Vector2 point = Vector3.LerpUnclamped(near, far, (TargetDepth - near.z) / (far.z - near.z));
            // Later targets are drawn over earlier ones.
            for (int i = targets.Count - 1; i >= 0; i--)
            {
                var target = targets[i];
                if (!target.unclickable && target.gameObject.activeInHierarchy && target.Area().Contains(point)) return target;
            }
            return null;
        }

        private void ReadSearchInput()
        {
            string before = query;
            bool wasFocused = searchFocused;
            foreach (char character in Input.inputString)
            {
                if (character == '\b') { if (query.Length > 0) query = query.Substring(0, query.Length - 1); }
                else if (character == '\n' || character == '\r') searchFocused = false;
                else if (!char.IsControl(character) && query.Length < 40) query += character;
            }
            if (Input.GetKeyDown(KeyCode.Delete)) query = "";
            if (query != before) { page = 0; Filter(); }
            if (query != before || searchFocused != wasFocused) Refresh();
        }

        private void ReadIntervalInput()
        {
            string before = intervalText;
            foreach (char character in Input.inputString)
            {
                if (character == '\b') { if (intervalText.Length > 0) intervalText = intervalText.Substring(0, intervalText.Length - 1); }
                else if (character == '\n' || character == '\r') { CommitInterval(); Refresh(); return; }
                else if (char.IsDigit(character) && intervalText.Length < 4) intervalText += character;
            }
            if (intervalText != before) Refresh();
        }

        // Clicking again with nothing typed changes pictures only on load.
        private void ToggleInterval()
        {
            if (intervalFocused && intervalText.Length == 0)
            {
                intervalFocused = false;
                target.SetInterval(0);
            }
            else if (intervalFocused) CommitInterval();
            else
            {
                intervalFocused = true;
                intervalText = "";
            }
            Refresh();
        }

        // Nothing typed keeps the painting's interval.
        private void CommitInterval()
        {
            intervalFocused = false;
            if (intervalText.Length > 0) target.SetInterval(Math.Min(int.Parse(intervalText), Plugin.MaxInterval));
        }

        // Navigation

        private void LoadListing(bool keepPage = false)
        {
            problem = null;
            if (rootIndex < 0)
            {
                listing = new List<LibraryEntry>();
                foreach (string path in roots) listing.Add(new LibraryEntry { Path = path, IsFolder = true });
            }
            else listing = PictureLibrary.List(folder, out problem);
            if (!keepPage) page = 0;
            Filter();
        }

        private void Filter()
        {
            shown = PictureLibrary.Filter(listing, query);
            page = Mathf.Clamp(page, 0, PictureLibrary.PageCount(shown.Count, PerPage) - 1);
        }

        private void Enter(LibraryEntry entry)
        {
            if (rootIndex < 0) rootIndex = roots.IndexOf(entry.Path);
            folder = entry.Path;
            query = "";
            searchFocused = false;
            LoadListing();
            Refresh();
        }

        private void Back()
        {
            if (rootIndex < 0) return;
            if (PictureLibrary.SamePath(folder, roots[rootIndex]))
            {
                rootIndex = -1;
                folder = null;
            }
            else folder = Path.GetDirectoryName(PictureLibrary.Normalize(folder));
            query = "";
            searchFocused = false;
            LoadListing();
            Refresh();
        }

        private bool AtTop => rootIndex < 0;

        private static bool Inside(string path, string rootPath) =>
            path != null && Directory.Exists(path) &&
            PictureLibrary.Normalize(path).StartsWith(PictureLibrary.Normalize(rootPath), StringComparison.OrdinalIgnoreCase);

        private static bool SameFolders(List<string> a, List<string> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private string PathLabel()
        {
            if (rootIndex < 0) return "Picture folders";
            string rootPath = PictureLibrary.Normalize(roots[rootIndex]);
            string name = Path.GetFileName(rootPath);
            if (string.IsNullOrEmpty(name)) name = rootPath;
            string current = PictureLibrary.Normalize(folder);
            string rest = current.Length > rootPath.Length ? current.Substring(rootPath.Length).Trim('\\', '/') : "";
            if (rest.Length == 0) return name;
            return name + " / " + string.Join(" / ", rest.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries));
        }

        private void ChangePage(int direction)
        {
            int next = Mathf.Clamp(page + direction, 0, PictureLibrary.PageCount(shown.Count, PerPage) - 1);
            if (next == page) return;
            page = next;
            Refresh();
        }

        // Actions

        private void OnCell(int index)
        {
            var cell = cells[index];
            if (target == null || !cell.HasEntry) return;
            searchFocused = false;
            if (excluding)
            {
                target.ToggleExcluded(cell.Entry.Path);
                Refresh();
                return;
            }
            if (cell.Entry.IsFolder) { Enter(cell.Entry); return; }
            // The picture showing now keeps its rotation, which may come from an older save.
            int turn = PictureLibrary.SamePath(cell.Entry.Path, target.Path) ? target.Rotation : Plugin.Memory.Rotation(cell.Entry.Path);
            target.Choose(cell.Entry.Path, mode, background, turn, filter);
            Close();
        }

        // Turns random on for the open folder, or off again, keeping the picture showing now.
        private void ToggleRandom()
        {
            if (target.IsRandom) target.StopRandom();
            else target.ChooseRandom(folder, mode, background, filter);
            Refresh();
        }

        // Exclusions can be set anywhere inside the folder the painting picks from.
        private bool CanExclude => target != null && target.IsRandom && !AtTop && PictureLibrary.IsWithin(folder, target.Source);

        // Applies straight away to a painting already showing a picture, otherwise to the next one chosen.
        private void SetMode(FitMode next)
        {
            mode = next;
            target.SetFit(mode, background, rotation, filter);
            Refresh();
        }

        private void SetBackground(string color)
        {
            background = color;
            target.SetFit(mode, background, rotation, filter);
            Refresh();
        }

        // Cycles 0, 90, 180 and 270 degrees clockwise.
        private void Rotate()
        {
            rotation = PictureFit.Rotation(rotation + 90);
            target.SetFit(mode, background, rotation, filter);
            // The picture keeps this rotation wherever it is shown again.
            Plugin.RememberRotation(target.Path, rotation);
            Refresh();
        }

        // Cycles None, Oil and Pixel. Applies straight away to a picture showing now, otherwise to the next one.
        private void CycleFilter()
        {
            filter = (PictureFilter)(((int)filter + 1) % Enum.GetValues(typeof(PictureFilter)).Length);
            target.SetFit(mode, background, rotation, filter);
            Refresh();
        }

        // Display

        private void Refresh()
        {
            if (holder == null || target == null) return;
            shownPath = target.Path;
            // A picture brings its own rotation, so the button turns the picture showing now.
            rotation = target.Path != null ? target.Rotation : 0;
            if (!CanExclude) excluding = false;
            titleText.text = excluding ? "Include or Exclude Pictures" : "Choose a Picture";
            pathText.text = Trim(PathLabel(), 70);
            SetVisible(backButton, !AtTop);
            SetText(searchButton, searchFocused ? query + "_" : query.Length > 0 ? query : "Search this folder",
                searchFocused || query.Length > 0 ? Ink : MutedInk);
            SetVisible(clearButton, query.Length > 0);

            string message = null;
            if (roots.Count == 0) message = "Add picture folders to the Picture folders setting\nin the config file or Configuration Manager.";
            else if (shown.Count == 0) message = problem ?? (query.Length > 0 ? "Nothing here matches \"" + query + "\"." : "No folders or PNG or JPG pictures here.");
            messageText.text = message ?? "";

            wanted.Clear();
            for (int i = 0; i < PerPage; i++)
            {
                int index = page * PerPage + i;
                var cell = cells[i];
                cell.HasEntry = message == null && index < shown.Count;
                cell.WaitingForThumbnail = false;
                if (!cell.HasEntry)
                {
                    SetVisible(cell.Folder, false);
                    cell.Thumb.gameObject.SetActive(false);
                    cell.Caption.text = cell.Status.text = "";
                    continue;
                }
                cell.Entry = shown[index];
                cell.Excluded = target.IsRandom && PictureLibrary.IsWithin(cell.Entry.Path, target.Source) &&
                    PictureLibrary.IsExcluded(cell.Entry.Path, target.Excluded);
                if (cell.Entry.IsFolder)
                {
                    SetVisible(cell.Folder, true);
                    cell.Thumb.gameObject.SetActive(false);
                    SetText(cell.Folder, Wrap(cell.Entry.Name, 13, 3), cell.Excluded ? MutedInk : Ink);
                    cell.Caption.text = cell.Excluded ? "excluded" : "folder";
                    cell.Caption.color = MutedInk;
                    cell.Status.text = "";
                }
                else
                {
                    SetVisible(cell.Folder, false);
                    cell.Caption.text = Trim(cell.Entry.Name, 22);
                    cell.Caption.color = PictureLibrary.SamePath(cell.Entry.Path, target.Path) ? MarkInk : cell.Excluded ? MutedInk : Ink;
                    ShowThumbnail(cell);
                    if (cell.WaitingForThumbnail) wanted.Add(cell.Entry.Path);
                }
            }
            PictureTextures.Instance?.WantThumbnails(wanted);

            int pages = PictureLibrary.PageCount(shown.Count, PerPage);
            pageText.text = message == null && pages > 1 ? "Page " + (page + 1) + " of " + pages : "";
            SetVisible(previousButton, message == null && page > 0);
            SetVisible(nextButton, message == null && page < pages - 1);
            SetVisible(randomButton, !AtTop || target.IsRandom);
            SetText(randomButton, "Random Picture", target.IsRandom ? MarkInk : Ink);
            SetVisible(excludeButton, CanExclude);
            SetText(excludeButton, excluding ? "Browse" : "Exclude", Ink);
            SetVisible(intervalButton, target.IsRandom && !Plugin.ChangeAllPaintings);
            string intervalLabel = intervalFocused
                ? intervalText.Length == 0 ? "Type minutes_" : "Change every " + intervalText + "_ min"
                : target.Interval == 0 ? "Change on load only" : "Change every " + target.Interval + " min";
            SetText(intervalButton, intervalLabel, Ink);

            for (int i = 0; i < modeButtons.Length; i++)
                SetText(modeButtons[i], ((FitMode)i).ToString(), (FitMode)i == mode ? MarkInk : Ink);
            SetVisible(rotateButton, target.Path != null);
            SetText(rotateButton, "Rotation: " + rotation, Ink);
            SetText(filterButton, "Filter: " + filter, filter == PictureFilter.None ? Ink : MarkInk);
            bool fit = mode == FitMode.Fit;
            borderLabel.text = fit ? "Border" : "";
            for (int i = 0; i < swatchButtons.Length; i++)
            {
                swatchButtons[i].gameObject.SetActive(fit);
                float size = Swatches[i] == background ? .22f : .17f;
                swatchButtons[i].transform.localScale = new Vector3(size, size, 1f);
            }
        }

        private void ShowThumbnail(Cell cell)
        {
            var textures = PictureTextures.Instance;
            var thumbnail = textures?.Thumbnail(cell.Entry.Path);
            if (thumbnail != null)
            {
                cell.ThumbMaterial.mainTexture = thumbnail;
                cell.ThumbMaterial.color = cell.Excluded ? ExcludedTint : Color.white;
                float aspect = thumbnail.width / (float)thumbnail.height;
                float width = ThumbWidth, height = ThumbWidth / aspect;
                if (height > ThumbHeight) { height = ThumbHeight; width = ThumbHeight * aspect; }
                cell.Thumb.transform.localScale = new Vector3(width, height, 1f);
                cell.Thumb.gameObject.SetActive(true);
                cell.Status.text = cell.Excluded ? "excluded" : "";
                cell.WaitingForThumbnail = false;
                return;
            }
            bool failed = textures != null && textures.ThumbnailFailed(cell.Entry.Path);
            // A plain card stays clickable while the thumbnail loads.
            cell.ThumbMaterial.mainTexture = Texture2D.whiteTexture;
            cell.ThumbMaterial.color = Placeholder;
            cell.Thumb.transform.localScale = new Vector3(ThumbWidth * .8f, ThumbHeight * .8f, 1f);
            cell.Thumb.gameObject.SetActive(true);
            cell.Status.text = failed ? "can't read" : "loading";
            cell.WaitingForThumbnail = !failed;
        }

        private static string Trim(string value, int maximum) =>
            value.Length <= maximum ? value : value.Substring(0, maximum - 3) + "...";

        private static string Wrap(string value, int width, int lines)
        {
            var result = new List<string>();
            string rest = value;
            while (rest.Length > 0 && result.Count < lines)
            {
                if (rest.Length <= width) { result.Add(rest); rest = ""; break; }
                int cut = rest.LastIndexOf(' ', width);
                if (cut <= 0) cut = width;
                result.Add(rest.Substring(0, cut).TrimEnd());
                rest = rest.Substring(cut).TrimStart();
            }
            if (rest.Length > 0) result[result.Count - 1] = Trim(result[result.Count - 1] + " " + rest, width);
            return string.Join("\n", result.ToArray());
        }

        // Construction

        private bool EnsureBuilt()
        {
            if (holder != null) return true;
            try
            {
                Build();
                return true;
            }
            catch (Exception exception)
            {
                Plugin.Log.LogError("Custom Paintings could not build its picture menu: " + exception);
                if (holder != null) Destroy(holder);
                holder = null;
                return false;
            }
        }

        private void Build()
        {
            var menu = FindObjectOfType<StartMenu>();
            var choice = menu != null ? ChoiceUiField?.GetValue(menu) as GameObject : null;
            if (choice == null) throw new InvalidOperationException("Sailwind's menu panel was not found.");
            var templateRoot = choice.transform;
            var confirm = templateRoot.Find("button confirm");
            var title = templateRoot.Find("text title")?.GetComponent<TextMesh>();
            var panel = templateRoot.Find("bg");
            fontTemplate = confirm != null ? confirm.Find("text")?.GetComponent<TextMesh>() : null;
            if (confirm == null || title == null || panel == null || fontTemplate == null)
                throw new InvalidOperationException("Sailwind's menu button, text or panel templates were not found.");
            buttonTemplate = confirm.gameObject;
            titleTemplate = title;
            // The menu pointer raycasts through this camera, which also draws the menu layer.
            uiCamera = GameObject.Find("UI camera")?.GetComponent<Camera>();
            flatShader = Shader.Find("Sprites/Default");
            flatFallback = panel.GetComponent<Renderer>()?.sharedMaterial;

            // Built inactive so cloned native components do not wake before they are replaced.
            holder = new GameObject("Custom Paintings picture menu");
            holder.SetActive(false);
            holder.layer = choice.layer;
            root = new GameObject("page").transform;
            root.gameObject.layer = choice.layer;
            root.SetParent(holder.transform, false);
            // The same frame as the native menu panels, raised to eye level.

            var sheet = Instantiate(panel.gameObject, root, false);
            sheet.name = "paper";
            sheet.transform.localPosition = new Vector3(0f, 0f, .06f);
            sheet.transform.localRotation = panel.localRotation;
            // The parchment mesh is rotated: its local Y is horizontal and its local Z vertical.
            // Mesh bounds remain available although the mesh itself is not readable.
            var mesh = sheet.GetComponent<MeshFilter>()?.sharedMesh;
            var size = mesh != null ? mesh.bounds.size : Vector3.one;
            sheet.transform.localScale = new Vector3(panel.localScale.x,
                PaperWidth / Mathf.Max(.01f, size.y), PaperHeight / Mathf.Max(.01f, size.z));

            // The game's pointer still raycasts while the menu is open. This stops it at the page, so
            // nothing behind the page reacts. It finds no button here.
            var blocker = new GameObject("pointer blocker");
            blocker.layer = root.gameObject.layer;
            blocker.transform.SetParent(root, false);
            blocker.transform.localPosition = new Vector3(0f, 0f, .06f);
            blocker.AddComponent<BoxCollider>().size = new Vector3(PaperWidth, PaperHeight, .02f);

            titleText = Label("Choose a Picture", 0f, 1.60f, .017f, Ink);
            pathText = Label("", 0f, 1.43f, .0095f, Ink);
            Button("Original Art", -2.17f, 1.27f, .74f, .17f, () => { target.ChooseOriginal(); Close(); });
            // Centred under the title, with Clear beside it while there is a search.
            searchButton = Button("Search this folder", 0f, 1.27f, 2.40f, .17f, () => { searchFocused = true; Refresh(); });
            clearButton = Button("Clear", 1.48f, 1.27f, .48f, .17f, () => { query = ""; page = 0; Filter(); Refresh(); });
            randomButton = Button("Random Picture", 2.17f, 1.27f, .74f, .17f, ToggleRandom);
            messageText = Label("", 0f, 0f, .0100f, Ink);

            for (int i = 0; i < PerPage; i++)
            {
                float x = (i % Columns - (Columns - 1) / 2f) * CellPitch;
                float y = RowY[i / Columns];
                int index = i;
                var cell = new Cell();
                cell.Folder = Button("Folder", x, y, ThumbWidth, ThumbHeight, () => OnCell(index));
                cell.Thumb = Flat("thumbnail " + i, x, y, .03f, out cell.ThumbMaterial);
                cell.Thumb.Clicked = () => OnCell(index);
                cell.Caption = Label("", x, y - ThumbHeight / 2f - .075f, .0088f, Ink);
                cell.Status = Label("", x, y, .0085f, Ink);
                cell.Status.transform.localPosition += new Vector3(0f, 0f, -.01f);
                cells[i] = cell;
            }

            modeButtons = new MenuButton[3];
            float[] modeX = { -2.30f, -1.82f, -1.26f };
            float[] modeWidth = { .44f, .44f, .58f };
            for (int i = 0; i < modeButtons.Length; i++)
            {
                var fitMode = (FitMode)i;
                modeButtons[i] = Button(fitMode.ToString(), modeX[i], -1.48f, modeWidth[i], .15f, () => SetMode(fitMode));
            }
            borderLabel = Label("", -.72f, -1.48f, .0090f, Ink);
            swatchButtons = new MenuButton[Swatches.Length];
            for (int i = 0; i < Swatches.Length; i++)
            {
                string color = Swatches[i];
                swatchButtons[i] = Flat("border " + color, -.45f + i * .21f, -1.48f, .03f, out var material);
                PictureFit.ParseColor(color, out float r, out float g, out float b);
                material.color = new Color(r, g, b, 1f);
                swatchButtons[i].Clicked = () => SetBackground(color);
            }

            filterButton = Button("Filter: None", 1.47f, -1.48f, .60f, .15f, CycleFilter);
            rotateButton = Button("Rotation: 0", 2.18f, -1.48f, .70f, .15f, Rotate);

            backButton = Button("Back", -2.20f, -1.72f, .60f, .17f, Back);
            excludeButton = Button("Exclude", -1.30f, -1.72f, .70f, .17f, () => { excluding = !excluding; Refresh(); });
            previousButton = Button("<", -.60f, -1.72f, .27f, .17f, () => ChangePage(-1));
            pageText = Label("", 0f, -1.72f, .0095f, Ink);
            nextButton = Button(">", .60f, -1.72f, .27f, .17f, () => ChangePage(1));
            intervalButton = Button("Change every 10 min", 1.32f, -1.72f, .96f, .17f, ToggleInterval);
            Button("Close", 2.20f, -1.72f, .60f, .17f, Close);
        }

        private TextMesh Label(string value, float x, float y, float scale, Color color)
        {
            var label = Instantiate(titleTemplate.gameObject, root, false);
            label.name = "label";
            label.transform.localPosition = new Vector3(x, y, titleTemplate.transform.localPosition.z);
            label.transform.localRotation = titleTemplate.transform.localRotation;
            label.transform.localScale = Vector3.one * scale;
            var text = label.GetComponent<TextMesh>();
            // The title template uses the italic face; native buttons use the bold one.
            text.font = fontTemplate.font;
            text.fontStyle = fontTemplate.fontStyle;
            text.fontSize = fontTemplate.fontSize;
            text.characterSize = fontTemplate.characterSize;
            text.GetComponent<Renderer>().sharedMaterial = fontTemplate.GetComponent<Renderer>().sharedMaterial;
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center;
            text.color = color;
            text.text = value;
            return text;
        }

        private MenuButton Button(string label, float x, float y, float width, float height, Action onClick)
        {
            var visual = Instantiate(buttonTemplate, root, false);
            visual.name = "button " + label;
            visual.transform.localPosition = new Vector3(x, y, buttonTemplate.transform.localPosition.z);
            visual.transform.localRotation = buttonTemplate.transform.localRotation;
            visual.transform.localScale = Vector3.one;
            var native = visual.GetComponentInChildren<StartMenuButton>(true);
            if (native == null) throw new InvalidOperationException("The cloned menu button has no pointer target.");
            var surface = native.transform;
            DestroyImmediate(native);
            // Scale the surface, not the root, so the lettering keeps its proportions.
            var mesh = surface.GetComponent<MeshFilter>()?.sharedMesh;
            var meshSize = mesh != null ? mesh.bounds.size : Vector3.one;
            surface.localScale = new Vector3(width / Mathf.Max(.01f, meshSize.x), height / Mathf.Max(.01f, meshSize.y), surface.localScale.z);
            var texts = visual.GetComponentsInChildren<TextMesh>(true);
            for (int i = 1; i < texts.Length; i++) texts[i].gameObject.SetActive(false);
            foreach (var collider in visual.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            var button = surface.gameObject.AddComponent<MenuButton>();
            button.Area = () => new Rect(x - width / 2f, y - height / 2f, width, height);
            targets.Add(button);
            button.Clicked = onClick;
            button.lookText = "";
            button.description = "";
            buttonWidths[button] = width;
            SetText(button, label, Ink);
            return button;
        }

        // A flat coloured or textured target, used for thumbnails and border swatches.
        private MenuButton Flat(string name, float x, float y, float z, out Material material)
        {
            var go = new GameObject(name);
            go.layer = root.gameObject.layer;
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(x, y, z);
            go.AddComponent<MeshFilter>().sharedMesh = Quad.Mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            material = flatShader != null ? new Material(flatShader) : new Material(flatFallback);
            material.mainTexture = Texture2D.whiteTexture;
            material.mainTextureScale = Vector2.one;
            material.mainTextureOffset = Vector2.zero;
            ownedMaterials.Add(material);
            renderer.sharedMaterial = material;
            var button = go.AddComponent<MenuButton>();
            var area = go.transform;
            // Thumbnails and swatches change size, so the area follows the quad's scale.
            button.Area = () => new Rect(area.localPosition.x - area.localScale.x / 2f,
                area.localPosition.y - area.localScale.y / 2f, area.localScale.x, area.localScale.y);
            targets.Add(button);
            return button;
        }

        private static TextMesh ButtonText(MenuButton button) =>
            button != null ? button.transform.parent.GetComponentInChildren<TextMesh>(true) : null;

        // Native-size lettering, shrunk for long labels and narrow buttons.
        private void SetText(MenuButton button, string value, Color color)
        {
            var text = ButtonText(button);
            if (text == null) return;
            text.text = value;
            text.color = color;
            int longest = 1;
            foreach (string line in value.Split('\n')) longest = Math.Max(longest, line.Length);
            buttonWidths.TryGetValue(button, out float width);
            // A glyph is about 3.85 times the text scale wide in page units; keep a margin.
            text.transform.localScale = Vector3.one * Mathf.Min(MaxButtonText, width * .85f / (3.85f * longest));
        }

        private static void SetVisible(MenuButton button, bool visible)
        {
            if (button != null) button.transform.parent.gameObject.SetActive(visible);
        }

        private void OnDestroy()
        {
            foreach (var material in ownedMaterials) if (material != null) Destroy(material);
            if (holder != null) Destroy(holder);
        }
    }
}
