using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CustomPaintings
{
    // Added to every native painting when it loads. Swaps the canvas material (slot 0) for a
    // copy showing the chosen picture and puts the original material back on request. Fit mode and
    // sideways pictures colour the canvas and show the picture on a thin quad just in front of it. The frame
    // material and the painting item itself are never changed.
    internal sealed class PaintingPicture : MonoBehaviour
    {
        private static readonly HashSet<string> reportedMeshes = new HashSet<string>();
        private ShipItem item;
        private SaveablePrefab saveable;
        private Renderer canvasRenderer;
        private Material[] originals;
        private Material custom;
        private CanvasShape canvas;
        private bool knownCanvas;
        private Texture2D picture;
        private float pictureAspect;
        private MeshRenderer overlay;
        private Material overlayMaterial;
        private bool failureReported;
        private readonly List<string> excluded = new List<string>();
        // The last pick from the save, shown again if nothing new can be picked.
        private string savedPick;
        // The previous picture, kept on the canvas until the new one is ready.
        private string fading;
        private PictureFilter fadingFilter;
        // The filter of the texture held for Path.
        private PictureFilter heldFilter;

        // The picture this painting shows or is waiting for, or null for its own art.
        public string Path { get; private set; }
        public FitMode Mode { get; private set; } = FitMode.Fill;
        public string Background { get; private set; } = PictureRecord.DefaultBackground;
        public int Rotation { get; private set; }
        public PictureFilter Filter { get; private set; }
        public bool CanChoose => item != null && item.sold && saveable != null && saveable.instanceId != 0;
        public int InstanceId => saveable != null ? saveable.instanceId : 0;
        // The folder this painting picks random pictures from, or null when it shows one chosen picture.
        public string Source { get; private set; }
        public bool IsRandom => Source != null;
        // Minutes between picks when intervals are set per painting.
        public int Interval { get; private set; }
        // Pictures already shown in this round of random picks.
        public HashSet<string> Shown { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public List<string> Excluded => Plugin.SharedExclusions ? Plugin.Memory.Excluded : excluded;

        // All 34 native paintings are plain ShipItems named "painting" with the canvas first.
        public static bool IsPainting(ShipItem item) =>
            item != null && item.GetType() == typeof(ShipItem) && item.name == "painting" &&
            item.GetComponent<Renderer>() != null && item.GetComponent<Renderer>().sharedMaterials.Length >= 1;

        public void Init(ShipItem shipItem)
        {
            item = shipItem;
            saveable = item.GetComponent<SaveablePrefab>();
            canvasRenderer = item.GetComponent<Renderer>();
            originals = canvasRenderer.sharedMaterials;
            var mesh = item.GetComponent<MeshFilter>()?.sharedMesh;
            string meshName = mesh != null ? mesh.name : "(no mesh)";
            knownCanvas = PictureFit.TryGetCanvas(meshName, out canvas);
            if (!knownCanvas && mesh != null && mesh.bounds.size.y > 0f)
                canvas = new CanvasShape { Width = mesh.bounds.size.x, Height = mesh.bounds.size.y };
            if (reportedMeshes.Add(meshName))
                Plugin.Log.LogInfo(knownCanvas
                    ? $"Frame {meshName}: canvas {canvas.Width:0.000} x {canvas.Height:0.000}, aspect {canvas.Aspect:0.000}."
                    : $"Frame {meshName} is not a known painting frame. Its shape is estimated from its outline, Fit shows as Fill and sideways pictures show upright.");
            if (saveable != null && saveable.instanceId != 0 &&
                Plugin.Store.TryGet(saveable.instanceId, saveable.prefabIndex, out var record))
            {
                Mode = record.FitMode;
                Background = record.BackgroundColor;
                Rotation = record.TurnDegrees;
                Filter = record.FilterKind;
                if (record.Source == null) Show(record.Path);
                else
                {
                    // A random painting shows a new pick each time it loads.
                    Source = record.Source;
                    Interval = record.Interval;
                    if (record.Excluded != null) excluded.AddRange(record.Excluded);
                    savedPick = record.Path;
                    RandomPictures.Instance?.Add(this);
                    RandomPictures.Instance?.Request(this);
                }
            }
        }

        // A picture chosen in the menu ends random picking. The painting's own exclusions stay in its
        // record until Original Art removes it.
        public void Choose(string path, FitMode mode, string background, int rotation, PictureFilter filter)
        {
            if (!CanChoose) return;
            EndRandom();
            Filter = filter;
            Use(path, mode, background, rotation);
        }

        public void ChooseRandom(string folder, FitMode mode, string background, PictureFilter filter)
        {
            if (!CanChoose) return;
            // A painting that is already random keeps its own interval.
            if (!IsRandom) Interval = Plugin.RandomInterval;
            Source = PictureLibrary.Normalize(folder);
            savedPick = null;
            Shown.Clear();
            Mode = mode;
            Background = background;
            Filter = filter;
            // Saved as random straight away, keeping the current picture until the first pick.
            if (Path != null) Use(Path, mode, background, Rotation);
            RandomPictures.Instance?.Add(this);
            RandomPictures.Instance?.Request(this, rescan: true);
        }

        // Null keeps the current picture, for a folder with nothing to pick.
        public void ShowRandom(string pick)
        {
            if (!IsRandom || !CanChoose) return;
            pick = pick ?? Path ?? savedPick;
            savedPick = null;
            // Nothing to pick and nothing showing: the painting keeps its original art and is not random.
            if (pick == null) EndRandom();
            else Use(pick, Mode, Background, Plugin.Memory.Rotation(pick));
        }

        // The current picture, if it is now excluded, is replaced straight away.
        public void ToggleExcluded(string path)
        {
            if (Plugin.SharedExclusions) Plugin.ToggleSharedExcluded(path);
            else
            {
                PictureLibrary.ToggleExcluded(excluded, path);
                if (Path != null && CanChoose) Use(Path, Mode, Background, Rotation);
            }
            if (IsRandom && Path != null && PictureLibrary.IsExcluded(Path, Excluded)) RandomPictures.Instance?.Request(this);
        }

        // Random off: the picture showing now stays as a chosen picture.
        public void StopRandom()
        {
            EndRandom();
            if (Path != null && CanChoose) Use(Path, Mode, Background, Rotation);
        }

        public void SetInterval(int minutes)
        {
            if (!IsRandom) return;
            Interval = minutes;
            RandomPictures.Instance?.Restart(this);
            if (Path != null && CanChoose) Use(Path, Mode, Background, Rotation);
        }

        private void EndRandom()
        {
            Source = null;
            savedPick = null;
            Shown.Clear();
            RandomPictures.Instance?.Remove(this);
        }

        private void Use(string path, FitMode mode, string background, int rotation)
        {
            Mode = mode;
            Background = background;
            Rotation = PictureFit.Rotation(rotation);
            Plugin.Store.Set(saveable.instanceId, saveable.prefabIndex, path, mode, background, Rotation, Source, excluded, Interval, Filter);
            failureReported = false;
            bool same = path == Path && Filter == heldFilter;
            // Choosing the same picture again retries a file that could not be loaded.
            if (same && picture == null) Show(null, false);
            if (same && Path != null) Apply();
            else Show(path);
        }

        // Changes how the current picture sits in its frame and how it is filtered.
        public void SetFit(FitMode mode, string background, int rotation, PictureFilter filter)
        {
            // Kept for a random painting's first pick when nothing shows yet.
            if (IsRandom) Filter = filter;
            if (Path == null || !CanChoose) return;
            Filter = filter;
            Use(Path, mode, background, rotation);
        }

        public void ChooseOriginal()
        {
            EndRandom();
            if (saveable != null) Plugin.Store.Remove(saveable.instanceId);
            Show(null, true);
        }

        // Shows the picture with the painting's filter.
        private void Show(string path, bool restore = true)
        {
            if (path == Path && (path == null || Filter == heldFilter)) return;
            // A shown picture stays held until its replacement is ready, so it is not unloaded while
            // still on the canvas when many paintings change at once.
            if (path != null && picture != null && fading == null)
            {
                fading = Path;
                fadingFilter = heldFilter;
            }
            else PictureTextures.Instance?.Release(Path, heldFilter, this);
            if (path == null) ReleaseFading();
            // Going back to the picture still showing: it is already held.
            else if (fadingFilter == Filter && string.Equals(fading, path, StringComparison.OrdinalIgnoreCase)) fading = null;
            Path = path;
            heldFilter = Filter;
            picture = null;
            if (path == null) { if (restore) RestoreOriginal(); }
            else PictureTextures.Instance?.Acquire(path, Filter, this);
        }

        private void ReleaseFading()
        {
            if (fading == null) return;
            PictureTextures.Instance?.Release(fading, fadingFilter, this);
            fading = null;
        }

        public void OnPictureReady(Texture2D texture, float aspect)
        {
            picture = texture;
            pictureAspect = aspect;
            Apply();
            ReleaseFading();
        }

        private void Apply()
        {
            if (canvasRenderer == null || picture == null) return;
            if (custom == null) custom = new Material(originals[0]) { name = originals[0].name + " (custom picture)" };
            // An estimated canvas has no known depth for the quad, so it keeps to the canvas itself.
            var mode = Mode == FitMode.Fit && !knownCanvas ? FitMode.Fill : Mode;
            int rotation = knownCanvas || Rotation == 180 ? Rotation : 0;
            var place = PictureFit.Place(mode, rotation, pictureAspect, canvas.Width, canvas.Height);
            if (custom.HasProperty("_Color"))
            {
                if (place.OnQuad)
                {
                    PictureFit.ParseColor(Background, out float r, out float g, out float b);
                    custom.color = new Color(r, g, b, 1f);
                }
                else custom.color = originals[0].HasProperty("_Color") ? originals[0].color : Color.white;
            }
            custom.mainTexture = place.OnQuad ? Texture2D.whiteTexture : (Texture)picture;
            custom.mainTextureScale = place.OnQuad ? Vector2.one : new Vector2(place.ScaleX, place.ScaleY);
            custom.mainTextureOffset = place.OnQuad ? Vector2.zero : new Vector2(place.OffsetX, place.OffsetY);
            var materials = (Material[])originals.Clone();
            materials[0] = custom;
            canvasRenderer.sharedMaterials = materials;

            if (place.OnQuad)
            {
                EnsureOverlay();
                overlayMaterial.mainTexture = picture;
                overlayMaterial.mainTextureScale = new Vector2(place.ScaleX, place.ScaleY);
                overlayMaterial.mainTextureOffset = new Vector2(place.OffsetX, place.OffsetY);
                // A few millimetres in front of the canvas, toward the viewer on -Z. Seen from the
                // front, a negative turn about Z is clockwise.
                overlay.transform.localPosition = new Vector3(canvas.CenterX, canvas.CenterY, canvas.Z - 0.003f);
                overlay.transform.localRotation = Quaternion.Euler(0f, 0f, -rotation);
                overlay.transform.localScale = new Vector3(place.QuadWidth, place.QuadHeight, 1f);
                overlay.enabled = true;
            }
            else if (overlay != null) overlay.enabled = false;
        }

        private void EnsureOverlay()
        {
            if (overlay != null) return;
            var go = new GameObject("Custom Paintings picture");
            go.layer = gameObject.layer;
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = Quad.Mesh;
            overlay = go.AddComponent<MeshRenderer>();
            overlay.shadowCastingMode = ShadowCastingMode.Off;
            overlayMaterial = new Material(originals[0]) { name = originals[0].name + " (custom picture overlay)" };
            if (overlayMaterial.HasProperty("_Color"))
                overlayMaterial.color = originals[0].HasProperty("_Color") ? originals[0].color : Color.white;
            overlay.sharedMaterial = overlayMaterial;
            // The native LOD group lists only the canvas renderer. Without this the picture would
            // stay visible after the painting is culled at a distance.
            var lods = GetComponent<LODGroup>();
            if (lods != null)
            {
                var levels = lods.GetLODs();
                if (levels.Length > 0)
                {
                    var renderers = new List<Renderer>(levels[0].renderers ?? new Renderer[0]) { overlay };
                    levels[0].renderers = renderers.ToArray();
                    lods.SetLODs(levels);
                }
            }
        }

        // The record stays, so the picture returns once the file can be read again.
        public void OnPictureFailed()
        {
            picture = null;
            RestoreOriginal();
            ReleaseFading();
            if (failureReported) return;
            failureReported = true;
            Plugin.Log.LogWarning("A painting keeps its original art because its picture could not be loaded: " + Path);
        }

        private void RestoreOriginal()
        {
            if (canvasRenderer != null && originals != null) canvasRenderer.sharedMaterials = originals;
            if (overlay != null) overlay.enabled = false;
            if (custom != null) Destroy(custom);
            custom = null;
        }

        private void OnDestroy()
        {
            RandomPictures.Instance?.Remove(this);
            PictureTextures.Instance?.Release(Path, heldFilter, this);
            ReleaseFading();
            if (custom != null) Destroy(custom);
            if (overlayMaterial != null) Destroy(overlayMaterial);
        }
    }

    // One unit quad in the XY plane facing -Z, the side the paintings and menus face.
    internal static class Quad
    {
        private static Mesh mesh;

        public static Mesh Mesh
        {
            get
            {
                if (mesh != null) return mesh;
                mesh = new Mesh { name = "Custom Paintings quad" };
                mesh.vertices = new[] { new Vector3(-.5f, -.5f, 0f), new Vector3(.5f, -.5f, 0f), new Vector3(.5f, .5f, 0f), new Vector3(-.5f, .5f, 0f) };
                mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
                mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
                mesh.tangents = new[] { new Vector4(1f, 0f, 0f, -1f), new Vector4(1f, 0f, 0f, -1f), new Vector4(1f, 0f, 0f, -1f), new Vector4(1f, 0f, 0f, -1f) };
                // Clockwise as seen from -Z, so the front face points at the viewer.
                mesh.triangles = new[] { 0, 3, 2, 0, 2, 1 };
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
