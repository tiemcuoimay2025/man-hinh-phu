using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;

namespace SecondScreen
{
    internal sealed class MusicTrack
    {
        public string Url { get; set; }
        public string Title { get; set; }
        public string Artist { get; set; }
        public string Length { get; set; }
        public int Plays { get; set; }
        internal string Id { get { var link = YouTubeLink.Parse(Url); return link == null ? null : link.Id; } }
        internal string Label { get { return string.IsNullOrWhiteSpace(Title) ? Id ?? "Playlist YouTube" : Title; } }

        internal static MusicTrack FromUrl(string url)
        {
            var link = YouTubeLink.Parse(url);
            return link == null ? null : new MusicTrack { Url = link.WatchUrl };
        }

        internal static BitmapImage Cover(string id)
        {
            if (!YouTubeLink.ValidVideoId(id)) return null;
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri("https://i.ytimg.com/vi/" + id + "/mqdefault.jpg");
            image.DecodePixelWidth = 160;
            image.EndInit();
            return image;
        }
    }

    internal sealed class VideoCollection
    {
        public string Name { get; set; }
        public List<MusicTrack> Videos { get; set; }
    }

    internal sealed class MusicShelf
    {
        public List<MusicTrack> Recent { get; set; }
        public List<MusicTrack> Favorites { get; set; }
        public List<MusicTrack> Queue { get; set; }
        public List<MusicTrack> Frequent { get; set; }
        public List<VideoCollection> Collections { get; set; }
        private string file;
        internal event Action Changed;
        internal bool SaveFailed { get; private set; }

        public MusicShelf()
        {
            Recent = new List<MusicTrack>();
            Favorites = new List<MusicTrack>();
            Queue = new List<MusicTrack>();
            Frequent = new List<MusicTrack>();
            Collections = new List<VideoCollection>();
        }

        internal void Load(string path)
        {
            file = path;
            if (!File.Exists(path)) return;
            try
            {
                var shelf = new JavaScriptSerializer().Deserialize<MusicShelf>(File.ReadAllText(path));
                if (shelf == null) return;
                Recent = Clean(shelf.Recent, 20);
                Favorites = Clean(shelf.Favorites, 100);
                Queue = Clean(shelf.Queue, 100);
                Frequent = Clean(shelf.Frequent, 100).Where(t => t.Plays > 0).ToList();
                Collections = (shelf.Collections ?? new List<VideoCollection>())
                    .Where(c => c != null && !string.IsNullOrWhiteSpace(c.Name)).Take(20)
                    .Select(c => new VideoCollection { Name = c.Name, Videos = Clean(c.Videos, 100) })
                    .Where(c => c.Videos.Count > 0).ToList();
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException)) throw;
                SaveFailed = true;
            }
        }

        private static List<MusicTrack> Clean(List<MusicTrack> tracks, int limit)
        {
            var result = new List<MusicTrack>();
            if (tracks == null) return result;
            foreach (var item in tracks.Where(t => t != null).Take(limit))
            {
                var link = YouTubeLink.Parse(item.Url);
                if (link == null) continue;
                item.Url = link.WatchUrl;
                result.Add(item);
            }
            return result;
        }

        private void Save()
        {
            if (file != null)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.WriteAllText(file + ".tmp", new JavaScriptSerializer().Serialize(this));
                    if (File.Exists(file)) File.Replace(file + ".tmp", file, null);
                    else File.Move(file + ".tmp", file);
                    SaveFailed = false;
                }
                catch (IOException) { SaveFailed = true; }
                catch (UnauthorizedAccessException) { SaveFailed = true; }
            }
            if (Changed != null) Changed();
        }

        internal void Played(MusicTrack track, bool count = true)
        {
            var previous = Frequent.FirstOrDefault(t => t.Url == track.Url);
            track.Plays = (previous == null ? 0 : Math.Min(1000000000, previous.Plays)) + (count ? 1 : 0);
            Frequent.RemoveAll(t => t.Url == track.Url);
            if (track.Plays > 0) Frequent.Insert(0, track);
            Frequent = Frequent.OrderByDescending(t => t.Plays).Take(100).ToList();
            Recent.RemoveAll(t => t.Url == track.Url);
            Recent.Insert(0, track);
            if (Recent.Count > 20) Recent.RemoveAt(20);
            int i = Favorites.FindIndex(t => t.Url == track.Url);
            if (i >= 0) Favorites[i] = track;
            Save();
        }

        internal bool Liked(MusicTrack track) { return track != null && Favorites.Any(t => t.Url == track.Url); }

        internal bool Like(MusicTrack track)
        {
            if (track == null) return false;
            if (Favorites.RemoveAll(t => t.Url == track.Url) == 0)
            {
                if (Favorites.Count >= 100) return false;
                Favorites.Insert(0, track);
            }
            Save();
            return true;
        }

        internal bool Add(MusicTrack track, bool first)
        {
            if (track == null || Queue.Count >= 100) return false;
            Queue.Insert(first ? 0 : Queue.Count, track);
            Save();
            return true;
        }

        internal MusicTrack Take(int index)
        {
            if (index < 0 || index >= Queue.Count) return null;
            var item = Queue[index];
            Queue.RemoveAt(index);
            Save();
            return item;
        }

        internal void MoveFirst(int index)
        {
            if (index <= 0 || index >= Queue.Count) return;
            var item = Queue[index];
            Queue.RemoveAt(index);
            Queue.Insert(0, item);
            Save();
        }

        internal void ClearQueue()
        {
            if (Queue.Count == 0) return;
            Queue.Clear();
            Save();
        }

        internal void AppendGroup(IEnumerable<MusicTrack> tracks)
        {
            var add = tracks.Where(t => t != null && !Queue.Any(q => q.Url == t.Url)).Take(100 - Queue.Count).ToList();
            if (add.Count != 0) { Queue.AddRange(add); Save(); }
        }

        internal bool QueueNextGroup(List<MusicTrack> tracks)
        {
            var pending = Queue.Where(q => !tracks.Any(t => t.Url == q.Url)).ToList();
            if (tracks.Count == 0 || tracks.Count - 1 + pending.Count > 100) return false;
            Queue = tracks.Skip(1).Concat(pending).ToList();
            Save();
            return true;
        }

        internal string SaveCollection(string name)
        {
            name = name.Trim();
            if (name.Length == 0 || name.Length > 48) return "Nhập tên danh sách từ 1 đến 48 ký tự.";
            if (Queue.Count == 0) return "Hãy thêm video vào hàng đợi trước.";
            if (Collections.Count >= 20) return "Đã đủ 20 danh sách trên máy.";
            if (Collections.Any(c => string.Equals(c.Name, name, StringComparison.CurrentCultureIgnoreCase)))
                return "Tên đã có. Hãy chọn tên khác.";
            Collections.Insert(0, new VideoCollection { Name = name, Videos = Queue.ToList() });
            Save();
            return SaveFailed ? "Chưa lưu được thư viện trên máy." : "";
        }

        internal void DeleteCollection(VideoCollection collection)
        {
            if (Collections.Remove(collection)) Save();
        }
    }
}
