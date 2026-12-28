using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Web;
using System.Web.Script.Serialization;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace SecondScreen
{
    // Query the normal YouTube results page in the same WebView2 profile as the player.
    // Only titles, channel names, durations and public video links leave the page.
    internal sealed class MusicLookup : IDisposable
    {
        internal readonly WebView2CompositionControl View = new WebView2CompositionControl {
            Focusable = false, IsHitTestVisible = false, IsTabStop = false };
        private Task startup;
        private bool closed;
        private int revision;
        private const string Extract = @"
          (() => {
            if(location.origin!=='https://www.youtube.com'||location.pathname!=='/results')return [];
            const items=[], seen=new Set();
            for(const card of document.querySelectorAll('ytd-video-renderer,yt-lockup-view-model')){
              if(card.closest('ytd-ad-slot-renderer, ytd-promoted-video-renderer'))continue;
              const a=card.querySelector('a#video-title[href],h3 a[href*=""/watch?""]');
              if(!a)continue;
              const id=new URL(a.href).searchParams.get('v');
              const title=(a.getAttribute('title')||a.textContent||'').trim();
              if(!id||!title||seen.has(id)||!/^[\w-]{11}$/.test(id))continue;
              const artist=Array.from(card.querySelectorAll('ytd-channel-name a,#channel-name a,a[href^=""/@""],a[href^=""/channel/""],a[href^=""/user/""]'))
                .map(el=>el.textContent.trim()).find(Boolean)||'';
              const badge=card.querySelector('ytd-thumbnail-overlay-time-status-renderer,yt-thumbnail-overlay-badge-view-model,.yt-badge-shape__text')?.textContent ||
                card.querySelector('a[href*=""/watch?""]')?.textContent || '';
              const stamp=badge.trim(), repeated=stamp.match(/^((?:\d+:)?\d+:\d{2})\1$/);
              const length=(repeated?repeated[1]:stamp).match(/^(?:\d+:)?\d+:\d{2}\b/);
              if(!length && !artist && new URL(a.href).searchParams.has('list'))continue;
              seen.add(id);
              items.push({Url:'https://www.youtube.com/watch?v='+id,Title:title.slice(0,200),Artist:artist.slice(0,100),Length:length?.[0]||''});
              if(items.length===12)break;
            }
            return items;
          })()";

        private async Task Start()
        {
            var environment = await YouTubeProfile.GetAsync();
            if (closed) return;
            await View.EnsureCoreWebView2Async(environment);
            if (closed) return;
            var core = View.CoreWebView2;
            core.IsMuted = true;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.NewWindowRequested += (s, e) => e.Handled = true;
            core.NavigationStarting += (s, e) => { if (!e.Uri.StartsWith("https://www.youtube.com/results?", StringComparison.Ordinal)) e.Cancel = true; };
        }

        internal void Cancel()
        {
            revision++;
            if (!closed && View.CoreWebView2 != null)
                try { View.CoreWebView2.Stop(); } catch (InvalidOperationException) { } catch (COMException) { }
        }

        internal async Task<List<MusicTrack>> Find(string term)
        {
            int token = ++revision;
            try
            {
                if (startup == null || startup.IsFaulted) startup = Start();
                await startup;
                if (closed || token != revision) return null;
                var core = View.CoreWebView2;
                core.Navigate(YouTubeSearchWindow.SearchAddress(term));
                var json = new JavaScriptSerializer { MaxJsonLength = 32000 };
                for (int i = 0; i < 42; i++)
                {
                    await Task.Delay(i < 10 ? 110 : 250);
                    if (closed || token != revision) return null;
                    Uri uri;
                    if (!Uri.TryCreate(core.Source, UriKind.Absolute, out uri) || uri.Host != "www.youtube.com" ||
                        uri.AbsolutePath != "/results" || HttpUtility.ParseQueryString(uri.Query)["search_query"] != term) continue;
                    string raw = await core.ExecuteScriptAsync(Extract);
                    if (closed || token != revision) return null;
                    if (string.IsNullOrEmpty(raw) || raw == "null" || raw == "[]") continue;
                    var items = json.Deserialize<List<MusicTrack>>(raw);
                    if (items == null) continue;
                    items.RemoveAll(t => t == null || YouTubeLink.Parse(t.Url) == null || string.IsNullOrWhiteSpace(t.Title));
                    if (items.Count >= 3 || (i >= 12 && items.Count > 0)) return items;
                }
            }
            catch (Exception ex)
            {
                if (!(ex is COMException || ex is IOException || ex is UnauthorizedAccessException || ex is WebView2RuntimeNotFoundException ||
                    ex is InvalidOperationException || ex is ArgumentException || ex is OperationCanceledException)) throw;
            }
            return null;
        }

        public void Dispose() { closed = true; revision++; View.Dispose(); }
    }
}
