using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SecondScreen
{
    internal static class GeminiMusic
    {
        internal static bool ValidQuery(string query)
        {
            return !string.IsNullOrWhiteSpace(query) && query.Length <= 180 && !query.Any(char.IsControl) &&
                !query.Contains("://") && query.Any(char.IsLetterOrDigit);
        }

        // Only unambiguous imperatives take the fast path. Questions and free-form requests go to Gemini.
        internal static GeminiReply Shortcut(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 240 || text.IndexOfAny(new[] {'?', '\n', '\r', ';'}) >= 0) return null;
            text = text.Trim().TrimEnd('.', '!', '…').Trim();
            var volume = Regex.Match(Normalize(text), @"^(?:(?:chinh|giam|tang|dat) )?am luong (?:nhac|youtube)(?: xuong| len| ve| con| o muc)? (\d{1,3})(?: phan tram)?$");
            int level;
            if (volume.Success && int.TryParse(volume.Groups[1].Value, out level) && level <= 100)
                return new GeminiReply { Action = "music_volume", Volume = level };
            string action;
            switch (Normalize(text))
            {
                case "dung nhac": case "tam dung nhac": case "ngung nhac": action = "pause_music"; break;
                case "phat tiep nhac": case "tiep tuc phat nhac": case "mo nhac tiep": action = "resume_music"; break;
                case "bai tiep theo": case "chuyen bai": case "chuyen bai tiep theo": case "qua bai": action = "next_music"; break;
                case "bai truoc": case "quay lai bai truoc": case "phat lai bai vua roi": action = "previous_music"; break;
                case "phat lai bai nay": case "phat lai tu dau": action = "restart_music"; break;
                case "them bai nay vao yeu thich": case "luu bai nay vao yeu thich": action = "favorite_music"; break;
                default:
                    var m = Regex.Match(text, @"^(?:mở|phát|bật|mo|phat|bat)\s+(?:you\s*tube\s+)?(bài(?: hát)?|ca khúc|bai(?: hat)?|nhạc|nhac)\s+(.+)$",RegexOptions.IgnoreCase);
                    if (!m.Success) return null;
                    string query = m.Groups[2].Value.Trim(' ', '"', '“', '”');
                    if (!ValidQuery(query) || Regex.IsMatch(Normalize(query), @"\b(duoc khong|the nao|lam sao|giup|cho anh|roi mo|va sau do|bang cach|hay khong|la gi)\b")) return null;
                    return new GeminiReply { Action = "play_music", Query = query, Discovery = Normalize(m.Groups[1].Value) == "nhac" };
            }
            return new GeminiReply { Action = action };
        }

        private static string Normalize(string raw)
        {
            var s = new StringBuilder();
            foreach (char c in (raw ?? "").ToLowerInvariant().Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                if (char.IsLetterOrDigit(c)) s.Append(c == 'đ' ? 'd' : c);
                else if (s.Length > 0 && s[s.Length - 1] != ' ') s.Append(' ');
            }
            return s.ToString().Trim();
        }

        internal static List<MusicTrack> Rank(GeminiReply request, List<MusicTrack> results, out bool ask)
        {
            string query = Normalize(request.Query);
            var words = query.Split(' ').Where(w => w != "cua" && w != "nhac" && w != "bai").Distinct().ToArray();
            var ranked = results.Where(t => t != null && t.Id != null).Select((t, i) => {
                string title = Normalize(t.Title), channel = Normalize(t.Artist);
                string full = " " + title + " " + channel + " ";
                double match = words.Count(w => full.Contains(" " + w + " ")) / (double)Math.Max(1, words.Length);
                double score = match * 100 - i * (request.Discovery ? 8 : 2);
                if (title.Contains(query)) score += 14;
                if (title == query) score += 10;
                if (Regex.IsMatch(title, @"\b(official|chinh thuc)\b") || channel.EndsWith(" topic")) score += 14;
                if (channel.EndsWith(" official") || channel.EndsWith("vevo")) score += 5;
                foreach (string variant in new[] {"karaoke","cover","remix","reaction","live","speed up","slowed","lofi","nonstop","medley"})
                    if ((" " + title + " ").Contains(" " + variant + " ") && !query.Contains(variant)) score -= 36;
                return new { Item = t, Match = match, Score = score, Channel = channel };
            }).OrderByDescending(x => x.Score).ToList();
            ask = ranked.Count != 0 && (request.Discovery ? ranked[0].Match < .35 :
                (ranked[0].Match < .75 || ranked[0].Score < 70 ||
                 (ranked.Count > 1 && ranked[0].Score - ranked[1].Score < 8 && ranked[0].Channel != ranked[1].Channel)));
            return ranked.Select(x => x.Item).Take(3).ToList();
        }
    }

    internal sealed partial class GeminiPanel
    {
        private bool musicBusy;
        private readonly ProgressBar musicProgress = new ProgressBar { Height = 3, Margin = new Thickness(0,6,0,2),
            BorderThickness = new Thickness(0), Background = Ui.Inset, Foreground = Ui.Blue, Visibility = Visibility.Collapsed };
        private readonly StackPanel musicChoices = new StackPanel();

        internal void MusicResult(string message, bool playing)
        {
            if (disposed || request != null || IsRecording || translation || !askReply.StartsWith("Đang mở ")) return;
            askReply = message;
            ShowStatus("YouTube", playing ? Ui.Green : Ui.Yellow);
            RefreshControls();
        }

        private void MusicProgress(bool active)
        {
            musicProgress.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            musicProgress.IsIndeterminate = active;
        }

        internal async Task<MusicTrack> FindMusicAsync(GeminiReply reply, CancellationToken token)
        {
            musicBusy = true;
            askReply = "";
            RefreshControls();
            MusicProgress(true);
            ShowStatus("Đang tìm trên YouTube · " + reply.Query, Ui.Blue);
            try
            {
                List<MusicTrack> results;
                using (var lookup = new MusicLookup())
                {
                    // A size-constrained host keeps the web search off the Notch layout.
                    var host = new Canvas { Height = 1, ClipToBounds = true, Opacity = 0, IsHitTestVisible = false };
                    lookup.View.Width = 800; lookup.View.Height = 550;
                    host.Children.Add(lookup.View);
                    Children.Add(host);
                    try
                    {
                        var search = lookup.Find(reply.Query);
                        if (await Task.WhenAny(search, Task.Delay(15000, token)) != search)
                        {
                            lookup.Cancel();
                            token.ThrowIfCancellationRequested();
                            throw new GeminiException("YouTube phản hồi chậm. Anh thử lại sau.");
                        }
                        results = await search;
                    }
                    finally { Children.Remove(host); }
                }
                token.ThrowIfCancellationRequested();
                bool ask;
                var tracks = GeminiMusic.Rank(reply, results ?? new List<MusicTrack>(), out ask);
                if (tracks.Count == 0) throw new GeminiException("Chưa tìm được bài trên YouTube. Anh thử thêm tên ca sĩ hoặc kiểm tra kết nối.");
                if (!ask) return tracks[0];
                MusicProgress(false);
                var picked = new TaskCompletionSource<MusicTrack>(TaskCreationOptions.RunContinuationsAsynchronously);
                foreach (var track in tracks)
                {
                    var item = track;
                    var button = Ui.Button("", () => picked.TrySetResult(item), Ui.Blue, item.Label, stretch:true);
                    var row = Ui.Columns(54,9,-1,24);
                    Ui.Put(row, new Image { Width=54, Height=32, Stretch=Stretch.UniformToFill, Source=MusicTrack.Cover(item.Id) });
                    Ui.Put(row, Ui.Vertical(Ui.Text(item.Label,NotchType.Body,Ui.Ink,true),
                        Ui.Text((item.Artist ?? "") + (string.IsNullOrEmpty(item.Length) ? "" : "  ·  " + item.Length),NotchType.Caption,Ui.Muted)),2);
                    Ui.Put(row,Ui.Icon(MusicControls.Play,Ui.Blue,15),3);
                    button.Content = row;
                    button.Margin = new Thickness(0,5,0,0);
                    button.Padding = new Thickness(7,5,7,5);
                    System.Windows.Automation.AutomationProperties.SetName(button, "Phát " + item.Label);
                    musicChoices.Children.Add(button);
                }
                ShowStatus("Anh muốn nghe bản nào? Chọn một bài để phát.", Ui.Blue);
                if (await Task.WhenAny(picked.Task, Task.Delay(60000,token)) != picked.Task)
                {
                    token.ThrowIfCancellationRequested();
                    throw new GeminiException("Đã hết thời gian chọn bài. Anh thử thêm tên ca sĩ nhé.");
                }
                return await picked.Task;
            }
            finally
            {
                musicChoices.Children.Clear();
                MusicProgress(false);
                musicBusy = false;
                if (!disposed) Changed();
            }
        }
    }
}
