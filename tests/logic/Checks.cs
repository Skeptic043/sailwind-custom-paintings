using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CustomPaintings
{
    internal static class Checks
    {
        private static int failures;

        private static void Check(bool condition, string name)
        {
            Console.WriteLine((condition ? "PASS: " : "FAIL: ") + name);
            if (!condition) failures++;
        }

        private static bool Near(float a, float b, float tolerance = 0.0005f) => Math.Abs(a - b) < tolerance;

        private static int Main()
        {
            Sizes();
            Cropping();
            Rotating();
            CanvasShapes();
            Saves();
            Folders();
            RandomSaves();
            RandomFolders();
            RandomPicks();
            Memory();
            Filters();
            Console.WriteLine(failures == 0 ? "All logic checks passed." : failures + " logic check(s) failed.");
            return failures == 0 ? 0 : 1;
        }

        private static void Sizes()
        {
            PictureFit.TargetSize(1600, 1200, 2048, out int w, out int h);
            Check(w == 1600 && h == 1200, "a picture within the limit keeps its size");
            PictureFit.TargetSize(1001, 751, 2048, out w, out h);
            Check(w == 1000 && h == 748, "sides round down to a multiple of 4 for compression");
            PictureFit.TargetSize(4000, 3000, 2048, out w, out h);
            Check(w == 2048 && h == 1536, "a large landscape picture shrinks its longer side to the limit");
            PictureFit.TargetSize(3000, 6000, 2048, out w, out h);
            Check(w == 1024 && h == 2048, "a large portrait picture shrinks its longer side to the limit");
            PictureFit.TargetSize(20000, 2, 192, out w, out h);
            Check(w == 192 && h == 4, "an extreme panorama still gets a usable texture size");
        }

        private static void Cropping()
        {
            // A 2:1 picture on a 1:1 canvas shows its middle half.
            PictureFit.Crop(FitMode.Fill, 2f, 1f, out float sx, out float sy, out float ox, out float oy);
            Check(Near(sx, 0.5f) && Near(sy, 1f) && Near(ox, 0.25f) && Near(oy, 0f), "Fill crops a wide picture evenly at the sides");
            PictureFit.Crop(FitMode.Fill, 0.5f, 1.6f, out sx, out sy, out ox, out oy);
            Check(Near(sx, 1f) && Near(sy, 0.3125f) && Near(oy, 0.34375f), "Fill crops a tall picture evenly at the top and bottom");
            // Whatever the shapes, the visible part of the picture has the canvas's shape.
            foreach (float picture in new[] { 0.4f, 0.75f, 1f, 1.5f, 3f })
            foreach (float canvas in new[] { 0.686f, 1.059f, 2.249f })
            {
                PictureFit.Crop(FitMode.Fill, picture, canvas, out sx, out sy, out ox, out oy);
                Check(Near(picture * sx / sy, canvas) && Near(ox * 2 + sx, 1f) && Near(oy * 2 + sy, 1f),
                    $"Fill: picture {picture} on canvas {canvas} covers the canvas without stretching");
                PictureFit.FitSize(picture, canvas, out float wf, out float hf);
                Check(Near(canvas * wf / hf, picture) && Math.Max(wf, hf) == 1f && wf <= 1f && hf <= 1f,
                    $"Fit: picture {picture} on canvas {canvas} shows whole, undistorted, touching two edges");
            }
            foreach (var mode in new[] { FitMode.Fit, FitMode.Stretch })
            {
                PictureFit.Crop(mode, 2f, 1f, out sx, out sy, out ox, out oy);
                Check(sx == 1f && sy == 1f && ox == 0f && oy == 0f, mode + " samples the whole picture");
            }
            PictureFit.Crop(FitMode.Fill, 1f, 1f, out sx, out sy, out ox, out oy);
            Check(sx == 1f && sy == 1f && ox == 0f && oy == 0f, "a matching picture is not cropped");
        }

        private static void Rotating()
        {
            Check(PictureFit.Rotation(0) == 0 && PictureFit.Rotation(90) == 90 && PictureFit.Rotation(360) == 0 &&
                PictureFit.Rotation(-90) == 270 && PictureFit.Rotation(100) == 90 && PictureFit.Rotation(450) == 90,
                "rotations are quarter turns from 0 to 270");

            var upright = PictureFit.Place(FitMode.Fill, 0, 2f, 1.6f, 1f);
            PictureFit.Crop(FitMode.Fill, 2f, 1.6f, out float sx, out float sy, out float ox, out float oy);
            Check(!upright.OnQuad && upright.ScaleX == sx && upright.OffsetX == ox && upright.ScaleY == sy && upright.OffsetY == oy,
                "an upright Fill picture stays on the canvas with the same crop as before");

            var flipped = PictureFit.Place(FitMode.Fill, 180, 2f, 1.6f, 1f);
            Check(!flipped.OnQuad && Near(flipped.ScaleX, -sx) && Near(flipped.OffsetX, ox + sx) &&
                Near(flipped.ScaleY, -1f) && Near(flipped.OffsetY, 1f),
                "an upside-down picture stays on the canvas with its crop reversed");

            // A 4:3 photo turned onto a tall 1 x 1.6 canvas fills it as a 1.6 x 1 frame of its own.
            var sideways = PictureFit.Place(FitMode.Fill, 90, 4f / 3f, 1f, 1.6f);
            Check(sideways.OnQuad && Near(sideways.QuadWidth, 1.6f) && Near(sideways.QuadHeight, 1f) &&
                Near(4f / 3f * sideways.ScaleX / sideways.ScaleY, 1.6f) && Near(sideways.ScaleX, 1f),
                "a sideways picture covers the canvas on a quad, cropped to the turned canvas shape");

            var fitSideways = PictureFit.Place(FitMode.Fit, 270, 2f, 1f, 1.6f);
            Check(fitSideways.OnQuad && Near(fitSideways.QuadWidth, 1.6f) && Near(fitSideways.QuadHeight, .8f) &&
                fitSideways.ScaleX == 1f && fitSideways.ScaleY == 1f,
                "a sideways Fit picture shows whole, sized within the turned canvas");

            var fitFlipped = PictureFit.Place(FitMode.Fit, 180, 2f, 1.6f, 1f);
            Check(fitFlipped.OnQuad && fitFlipped.ScaleX == 1f && fitFlipped.OffsetX == 0f,
                "an upside-down Fit picture is turned with its quad, not its texture range");
        }

        private static void CanvasShapes()
        {
            Check(PictureFit.TryGetCanvas("painting_vertical_long", out var canvas) && Near(canvas.Aspect, 0.686f, 0.001f),
                "each native frame mesh has a known canvas shape");
            Check(PictureFit.TryGetCanvas("painting_wide Instance", out canvas) && Near(canvas.Aspect, 1.841f, 0.001f),
                "an instanced mesh name still finds its frame");
            Check(!PictureFit.TryGetCanvas("some_mod_frame", out _) && !PictureFit.TryGetCanvas(null, out _),
                "an unknown mesh is left to the outline fallback");
            PictureFit.ParseColor("#5A1E1E", out float r, out float g, out float b);
            Check(Near(r, 90 / 255f) && Near(g, 30 / 255f) && Near(b, 30 / 255f), "border colours are read from #RRGGBB");
            PictureFit.ParseColor("red", out r, out g, out b);
            Check(r == 0f && g == 0f && b == 0f, "an unreadable border colour is black");
        }

        private static void Saves()
        {
            var store = new PictureStore();
            store.Set(-1234, 120, @"D:\Pictures\boat.png", FitMode.Fill, PictureRecord.DefaultBackground);
            store.Set(99, 261, @"D:\Pictures\Long name ünïcode.jpg", FitMode.Fit, "#E8DCC0");
            store.Set(7, 250, @"D:\Pictures\tall.png", FitMode.Fill, null, 270);
            string json = store.Serialize();
            Check(!json.Contains("Fill") && !json.Contains("#000000") && json.Split(new[] { "Rotation" }, StringSplitOptions.None).Length == 2,
                "default mode, border and rotation are left out of the save");
            var loaded = new PictureStore();
            Check(loaded.Load(json) && loaded.Count == 3 && loaded.Writable, "saved pictures load back");
            Check(loaded.TryGet(7, 250, out var turned) && turned.TurnDegrees == 270, "a rotation round-trips");
            Check(loaded.TryGet(99, 261, out var record) && record.Path == @"D:\Pictures\Long name ünïcode.jpg" &&
                record.FitMode == FitMode.Fit && record.BackgroundColor == "#E8DCC0",
                "a picture path, fit mode and border colour round-trip exactly");
            Check(loaded.TryGet(-1234, 120, out record) && record.FitMode == FitMode.Fill && record.BackgroundColor == "#000000" && record.TurnDegrees == 0,
                "a record without a mode, border or rotation means upright Fill on black");
            Check(!loaded.TryGet(-1234, 121, out _), "a different painting under the same ID gets no picture");
            loaded.Remove(-1234);
            Check(!loaded.TryGet(-1234, 120, out _) && loaded.Count == 2, "restoring the original art removes the record");
            var future = new PictureStore();
            Check(future.Load("{\"Schema\":1,\"Pictures\":[{\"InstanceId\":5,\"PrefabIndex\":1,\"Path\":\"a.png\",\"Mode\":\"Tile\"}]}") &&
                future.TryGet(5, 1, out record) && record.FitMode == FitMode.Fill, "an unknown fit mode shows as Fill");

            Check(new PictureStore().Load(null), "a save without picture data loads");
            foreach (string bad in new[] { "{not json", "{\"Schema\":2,\"Pictures\":[]}",
                "{\"Schema\":1,\"Pictures\":[{\"InstanceId\":0,\"PrefabIndex\":1,\"Path\":\"a.png\"}]}",
                "{\"Schema\":1,\"Pictures\":[{\"InstanceId\":5,\"PrefabIndex\":1,\"Path\":\"a.png\"},{\"InstanceId\":5,\"PrefabIndex\":1,\"Path\":\"b.png\"}]}" })
            {
                var refused = new PictureStore();
                Check(!refused.Load(bad) && !refused.Writable && refused.Count == 0,
                    "unreadable or unknown picture data is refused and left unwritten: " + bad);
            }
            var replaced = new PictureStore();
            replaced.Load("{not json");
            replaced.Set(7, 120, "a.png", FitMode.Fill, null);
            Check(replaced.Writable && replaced.Count == 1, "choosing a picture replaces unreadable saved data so new choices are saved");
        }

        private static void Folders()
        {
            var parsed = PictureLibrary.ParseFolders(@" D:\Pictures | ""E:\Ship Art"" ||D:\Pictures ");
            Check(parsed.SequenceEqual(new[] { @"D:\Pictures", @"E:\Ship Art" }), "folders are split, trimmed, unquoted and deduplicated");
            Check(PictureLibrary.ParseFolders("").Count == 0, "no folders configured");

            var names = new[] { "photo 10.jpg", "Photo 2.jpg", "photo 1.jpg", "beach.png", "photo 02b.jpg" }.ToList();
            names.Sort(PictureLibrary.NaturalCompare);
            Check(names.SequenceEqual(new[] { "beach.png", "photo 1.jpg", "Photo 2.jpg", "photo 02b.jpg", "photo 10.jpg" }),
                "names sort the way people number files, ignoring case");

            string root = Path.Combine(Path.GetTempPath(), "custompaintings-checks-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(root, "Trip 10", "deeper"));
                Directory.CreateDirectory(Path.Combine(root, "Trip 9"));
                Directory.CreateDirectory(Path.Combine(root, "zebra"));
                foreach (string file in new[] { "b.PNG", "a.jpg", "notes.txt", "Trip 10/c.jpeg", "Trip 10/deeper/d.png", "trip map.png" })
                    File.WriteAllBytes(Path.Combine(root, file), new byte[0]);
                var entries = PictureLibrary.List(root, out string problem);
                var listed = entries.Select(e => (e.IsFolder ? "folder:" : "") + e.Name).ToList();
                Check(problem == null && listed.SequenceEqual(new[] { "folder:Trip 9", "folder:Trip 10", "folder:zebra", "a", "b", "trip map" }),
                    "a folder lists its subfolders first, then its own PNG and JPG pictures, without reading deeper");
                var matches = PictureLibrary.Filter(entries, " TRIP ").Select(e => e.Name).ToList();
                Check(matches.SequenceEqual(new[] { "Trip 9", "Trip 10", "trip map" }),
                    "search matches folders and pictures in the open folder only, ignoring case and spaces around the query");
                Check(PictureLibrary.Filter(entries, "").Count == entries.Count, "an empty search shows everything");
            }
            finally { Directory.Delete(root, true); }
            var missing = PictureLibrary.List(Path.Combine(root, "gone"), out string missingProblem);
            Check(missing.Count == 0 && missingProblem != null, "a missing folder reports a problem instead of failing");
            Check(PictureLibrary.PageCount(0, 10) == 1 && PictureLibrary.PageCount(10, 10) == 1 && PictureLibrary.PageCount(11, 10) == 2,
                "page counts round up and never drop below one");
        }

        private static void RandomSaves()
        {
            var store = new PictureStore();
            store.Set(1, 120, @"D:\Pictures\boat.png", FitMode.Fill, null);
            Check(!store.Serialize().Contains("Source") && !store.Serialize().Contains("Excluded"),
                "a chosen picture saves no random fields");
            var excluded = new List<string> { @"D:\Pictures\Ships\Old", @"D:\Pictures\Ships\wreck.png" };
            store.Set(2, 121, @"D:\Pictures\Ships\brig.png", FitMode.Fit, null, 90, @"D:\Pictures\Ships", excluded, 25);
            store.Set(3, 122, @"D:\Pictures\cat.png", FitMode.Fill, null, 0, null, null, 25);
            excluded.Clear();
            var loaded = new PictureStore();
            Check(loaded.Load(store.Serialize()) && loaded.TryGet(2, 121, out var record) &&
                record.Source == @"D:\Pictures\Ships" && record.Path == @"D:\Pictures\Ships\brig.png" &&
                record.Excluded.SequenceEqual(new[] { @"D:\Pictures\Ships\Old", @"D:\Pictures\Ships\wreck.png" }) && record.Interval == 25,
                "a random painting's folder, current pick, exclusions and interval round-trip, unaffected by later list changes");
            Check(loaded.TryGet(3, 122, out record) && record.Interval == 0 &&
                store.Serialize().Split(new[] { "Interval" }, StringSplitOptions.None).Length == 2,
                "a chosen picture keeps no interval");
            var older = new PictureStore();
            Check(older.Load("{\"Schema\":1,\"Pictures\":[{\"InstanceId\":5,\"PrefabIndex\":1,\"Path\":\"a.png\",\"Rotation\":90}]}") &&
                older.TryGet(5, 1, out record) && record.Source == null && record.Excluded == null && record.TurnDegrees == 90,
                "a 0.1.10 save loads as a chosen picture with its rotation");
        }

        private static void RandomFolders()
        {
            Check(PictureLibrary.IsWithin(@"D:\Pics\a.png", @"D:\Pics") && PictureLibrary.IsWithin(@"D:\Pics", @"d:\pics\") &&
                PictureLibrary.IsWithin(@"D:\Pics\x\y.png", @"D:/Pics/x") && !PictureLibrary.IsWithin(@"D:\Pics2\a.png", @"D:\Pics") &&
                !PictureLibrary.IsWithin(@"D:\Pics", @"D:\Pics\x") && !PictureLibrary.IsWithin(null, @"D:\Pics"),
                "a path is inside a folder only at a folder boundary, ignoring case and slash style");
            var excluded = new List<string> { @"D:\Pics\Old", @"D:\Pics\New\bad.png" };
            Check(PictureLibrary.IsExcluded(@"D:\Pics\Old\Deep\a.png", excluded) && PictureLibrary.IsExcluded(@"D:\Pics\new\BAD.png", excluded) &&
                !PictureLibrary.IsExcluded(@"D:\Pics\New\good.png", excluded) && !PictureLibrary.IsExcluded(@"D:\Pics\Older\a.png", excluded) &&
                !PictureLibrary.IsExcluded(@"D:\Pics\a.png", null),
                "an excluded folder excludes everything below it, and an excluded picture only itself");
            PictureLibrary.ToggleExcluded(excluded, @"d:\pics\old\");
            PictureLibrary.ToggleExcluded(excluded, @"D:\Pics\Ships");
            Check(excluded.SequenceEqual(new[] { @"D:\Pics\New\bad.png", @"D:\Pics\Ships" }), "toggling excludes a path or includes it again");

            string root = Path.Combine(Path.GetTempPath(), "custompaintings-random-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(root, "One", "Deep", "Deeper"));
                Directory.CreateDirectory(Path.Combine(root, "Two"));
                foreach (string file in new[] { "top.png", "notes.txt", "One/a.jpg", "One/Deep/b.jpeg", "One/Deep/Deeper/c.PNG", "Two/d.png" })
                    File.WriteAllBytes(Path.Combine(root, file), new byte[0]);
                var all = PictureLibrary.Collect(root).Select(path => path.Substring(root.Length + 1).Replace('\\', '/')).OrderBy(p => p, StringComparer.Ordinal).ToList();
                Check(all.SequenceEqual(new[] { "One/Deep/Deeper/c.PNG", "One/Deep/b.jpeg", "One/a.jpg", "Two/d.png", "top.png" }),
                    "a random folder includes pictures in all its subfolders and nothing else");
                var one = PictureLibrary.Collect(Path.Combine(root, "One"));
                Check(one.Count == 3, "choosing a subfolder picks only from that subfolder and below");
            }
            finally { Directory.Delete(root, true); }
            Check(PictureLibrary.Collect(Path.Combine(root, "gone")).Count == 0, "a missing random folder has nothing to pick");
        }

        private static void RandomPicks()
        {
            var random = new Random(4);
            var candidates = new List<string> { "a", "b", "c", "d", "e" };
            var shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string current = "a";
            bool neverCurrent = true, fullRounds = true;
            for (int round = 0; round < 20; round++)
            {
                var seen = new HashSet<string>();
                for (int i = 0; i < candidates.Count - 1; i++)
                {
                    string next = PictureLibrary.NextRandom(candidates, current, shown, random);
                    if (next == current) neverCurrent = false;
                    if (!seen.Add(next)) fullRounds = false;
                    current = next;
                }
            }
            Check(neverCurrent, "a random pick never repeats the picture showing now");
            Check(fullRounds, "every other picture is shown once before any repeats");
            Check(PictureLibrary.NextRandom(new List<string> { "only.png" }, "ONLY.png", shown, random) == "only.png",
                "a folder with one picture keeps showing it");
            Check(PictureLibrary.NextRandom(new List<string>(), "a", shown, random) == null, "an empty folder gives no pick");
        }

        private static void Filters()
        {
            Check(PictureFilters.PixelBlocks(0f) == 256 && PictureFilters.PixelBlocks(1f) == 32 &&
                PictureFilters.PixelBlocks(.5f) < 256 && PictureFilters.PixelBlocks(.5f) > 32,
                "pixelation runs from 256 to 32 squares along the longer side");
            // A 512x256 picture, left half red and right half blue, with spare bytes after it like mipmap space.
            int w = 512, h = 256;
            var picture = new byte[w * h * 3 + 100];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 3;
                    picture[i] = (byte)(x < w / 2 ? 200 : 0);
                    picture[i + 2] = (byte)(x < w / 2 ? 0 : 200);
                }
            var pixels = PictureFilters.Apply(PictureFilter.Pixel, 100, (byte[])picture.Clone(), w, h, out int pw, out int ph);
            Check(pw == 32 && ph == 16 && pixels.Length == 32 * 16 * 3, "Pixel shrinks the picture to its squares, keeping its shape");
            Check(pixels[0] == 200 && pixels[2] == 0 && pixels[(31) * 3 + 2] == 200 && pixels[31 * 3] == 0,
                "each square is the average colour of the area it covers");
            var small = new byte[20 * 10 * 3];
            Check(PictureFilters.Apply(PictureFilter.Pixel, 0, small, 20, 10, out int sw, out int sh) == small && sw == 20 && sh == 10,
                "a picture already smaller than the squares is left as it is");

            var oil = PictureFilters.Apply(PictureFilter.Oil, 100, (byte[])picture.Clone(), w, h, out int ow, out int oh);
            int left = (h / 2 * w + 10) * 3, right = (h / 2 * w + w - 10) * 3;
            Check(ow == w && oh == h && oil[left] > oil[left + 2] && oil[right + 2] > oil[right] &&
                oil.Skip(w * h * 3).All(b => b == 0),
                "Oil keeps the picture's size and its hard edges, and leaves bytes after the picture alone");
            Check(PictureFilters.Apply(PictureFilter.Oil, 0, (byte[])picture.Clone(), w, h, out _, out _).SequenceEqual(picture) &&
                PictureFilters.Apply(PictureFilter.None, 100, (byte[])picture.Clone(), w, h, out _, out _).SequenceEqual(picture),
                "Oil at 0 and no filter leave the picture unchanged");

            var store = new PictureStore();
            store.Set(1, 120, "a.png", FitMode.Fill, null, 0, null, null, 0, PictureFilter.Oil);
            store.Set(2, 120, "b.png", FitMode.Fill, null);
            var loaded = new PictureStore();
            Check(loaded.Load(store.Serialize()) && loaded.TryGet(1, 120, out var record) && record.FilterKind == PictureFilter.Oil &&
                loaded.TryGet(2, 120, out record) && record.FilterKind == PictureFilter.None && !store.Serialize().Contains("None"),
                "a painting's filter round-trips, and no filter is left out of the save");
            var future = new PictureStore();
            Check(future.Load("{\"Schema\":1,\"Pictures\":[{\"InstanceId\":5,\"PrefabIndex\":1,\"Path\":\"a.png\",\"Filter\":\"Watercolour\"}]}") &&
                future.TryGet(5, 1, out record) && record.FilterKind == PictureFilter.None, "an unknown filter shows the picture unfiltered");
        }

        private static void Memory()
        {
            var memory = new PictureMemory();
            Check(memory.Load(null) && memory.Rotation(@"D:\a.png") == 0, "an unrotated picture is upright");
            memory.SetRotation(@"D:\Pics\a.png", 90);
            memory.SetRotation(@"D:\Pics\b.png", 450);
            memory.SetRotation(@"D:\Pics\c.png", 180);
            memory.SetRotation(@"D:\Pics\c.png", 0);
            memory.ToggleExcluded(@"D:\Pics\Old");
            string json = memory.Serialize();
            var loaded = new PictureMemory();
            Check(loaded.Load(json) && loaded.Rotation(@"d:\pics\A.PNG") == 90 && loaded.Rotation(@"D:\Pics\b.png") == 90 &&
                loaded.Rotation(@"D:\Pics\c.png") == 0 && !json.Contains("c.png"),
                "each picture's rotation round-trips, and upright pictures are not stored");
            Check(loaded.Excluded.SequenceEqual(new[] { @"D:\Pics\Old" }), "shared exclusions round-trip");
            var refused = new PictureMemory();
            Check(!refused.Load("{broken") && !refused.Writable && refused.Rotation(@"D:\Pics\a.png") == 0,
                "an unreadable picture settings file is left unwritten");
            refused.SetRotation(@"D:\Pics\a.png", 270);
            Check(refused.Writable, "rotating a picture replaces an unreadable picture settings file");
        }
    }
}
