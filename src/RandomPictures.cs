using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace CustomPaintings
{
    // Picks pictures for random paintings when they load and on the Random interval timer. A
    // folder is listed with all its subfolders on a worker thread, so a large collection does not
    // stall the game, and the listing is shared by every painting using that folder until the next
    // tick lists it again.
    internal sealed class RandomPictures : MonoBehaviour
    {
        private readonly List<PaintingPicture> paintings = new List<PaintingPicture>();
        private readonly Dictionary<string, List<string>> listings = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<PaintingPicture>> waiting = new Dictionary<string, List<PaintingPicture>>(StringComparer.OrdinalIgnoreCase);
        // Listings finished on the worker thread, handed over under the lock.
        private readonly List<KeyValuePair<string, List<string>>> finished = new List<KeyValuePair<string, List<string>>>();
        private readonly System.Random random = new System.Random();
        // Seconds since each painting's last pick, when intervals are set per painting.
        private readonly Dictionary<PaintingPicture, float> timers = new Dictionary<PaintingPicture, float>();
        private float elapsed;

        internal static RandomPictures Instance { get; private set; }

        private void Awake() => Instance = this;

        public void Add(PaintingPicture painting)
        {
            if (!paintings.Contains(painting)) paintings.Add(painting);
        }

        public void Remove(PaintingPicture painting)
        {
            paintings.Remove(painting);
            timers.Remove(painting);
        }

        // A painting given a new interval starts counting it from now.
        public void Restart(PaintingPicture painting) => timers.Remove(painting);

        // Loading a save or starting a new game lists every folder afresh and restarts the timer.
        public void Reset()
        {
            listings.Clear();
            timers.Clear();
            elapsed = 0f;
        }

        public void Request(PaintingPicture painting, bool rescan = false)
        {
            string source = painting.Source;
            if (source == null) return;
            if (rescan) listings.Remove(source);
            if (listings.TryGetValue(source, out var listing))
            {
                Deliver(painting, listing);
                return;
            }
            if (waiting.TryGetValue(source, out var queue))
            {
                if (!queue.Contains(painting)) queue.Add(painting);
                return;
            }
            waiting[source] = new List<PaintingPicture> { painting };
            ThreadPool.QueueUserWorkItem(_ =>
            {
                List<string> found;
                try { found = PictureLibrary.Collect(source); }
                catch (Exception) { found = new List<string>(); }
                lock (finished) finished.Add(new KeyValuePair<string, List<string>>(source, found));
            });
        }

        private void Deliver(PaintingPicture painting, List<string> listing)
        {
            // Removed, ended or moved to another folder while the folder was listed.
            if (painting == null || !painting.IsRandom) return;
            var excluded = painting.Excluded;
            var candidates = excluded.Count == 0 ? listing : listing.FindAll(path => !PictureLibrary.IsExcluded(path, excluded));
            painting.ShowRandom(PictureLibrary.NextRandom(candidates, painting.Path, painting.Shown, random));
        }

        private void Update()
        {
            if (finished.Count > 0) DeliverFinished();
            Tick();
        }

        private void DeliverFinished()
        {
            List<KeyValuePair<string, List<string>>> done;
            lock (finished)
            {
                done = new List<KeyValuePair<string, List<string>>>(finished);
                finished.Clear();
            }
            foreach (var pair in done)
            {
                listings[pair.Key] = pair.Value;
                if (!waiting.TryGetValue(pair.Key, out var queue)) continue;
                waiting.Remove(pair.Key);
                foreach (var painting in queue)
                {
                    if (painting == null) continue;
                    // A painting moved to another folder meanwhile has already asked for that one.
                    if (PictureLibrary.SamePath(painting.Source, pair.Key)) Deliver(painting, pair.Value);
                }
            }
        }

        // Real minutes of play: the timers stop while the game is paused or a menu is open.
        private void Tick()
        {
            if (paintings.Count == 0) return;
            if (!GameState.playing || GameState.currentlyLoading || Time.timeScale == 0f) return;
            if (PicturePicker.Instance != null && PicturePicker.Instance.IsOpen) return;
            float seconds = Time.unscaledDeltaTime;
            paintings.RemoveAll(painting => painting == null);
            if (!Plugin.ChangeAllPaintings)
            {
                // Each painting on its own interval, listing its folder afresh each time.
                foreach (var painting in paintings.ToArray())
                {
                    if (painting.Interval <= 0) continue;
                    timers.TryGetValue(painting, out float time);
                    time += seconds;
                    if (time >= painting.Interval * 60f)
                    {
                        time = 0f;
                        Request(painting, rescan: true);
                    }
                    timers[painting] = time;
                }
                return;
            }
            int minutes = Plugin.RandomInterval;
            if (minutes <= 0) return;
            elapsed += seconds;
            if (elapsed < minutes * 60f) return;
            elapsed = 0f;
            listings.Clear();
            foreach (var painting in paintings.ToArray()) Request(painting);
        }
    }
}
