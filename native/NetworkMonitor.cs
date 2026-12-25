using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace YunMingChaoFullscreen
{
    internal sealed class NetworkMonitorState
    {
        internal bool IsDegraded;
        internal bool LastProbeOk;
        internal long LastRttMs;
        internal int ConsecutiveFailures;
        internal int SuccessCount;
        internal int FailureCount;
        internal int OutageCount;
        internal long LastOutageMs;
        internal string LastError;
    }

    // Small, dependency-free connectivity watchdog. It detects black-holed connections
    // (adapter says "connected" but requests silently time out) and lets the host
    // retry failed navigations the moment real connectivity returns.
    internal sealed class NetworkMonitor : IDisposable
    {
        private const string ProbeUrl = "https://mc.kurogames.com/cloud/favicon.ico";
        private static readonly string[] WarmHosts = new string[]
        {
            "mc.kurogames.com",
            "usercenter.kurogames.com",
            "aki-config-huoshan.aki-game.com",
            "cloud-game-sh.aki-game.com",
            "gamematrix.qq.com",
            "paas-gateway.vlinkcloud.cn",
            "sdkapi.kurogame.com"
        };

        private readonly HttpClient _client;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly object _gate = new object();
        private readonly Action<NetworkMonitorState> _probeCompleted;
        private Task _loop;
        private bool _disposed;

        private bool _degraded;
        private bool _lastProbeOk;
        private long _lastRttMs = -1;
        private int _consecutiveFailures;
        private int _successCount;
        private int _failureCount;
        private int _outageCount;
        private long _lastOutageMs;
        private string _lastError = "";
        private long _outageStartedTimestamp;

        internal NetworkMonitor(Action<NetworkMonitorState> probeCompleted, bool useProxy)
        {
            _probeCompleted = probeCompleted;
            HttpClientHandler handler = new HttpClientHandler();
            handler.UseCookies = false;
            handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            handler.UseProxy = useProxy;
            _client = new HttpClient(handler);
            _client.Timeout = TimeSpan.FromMilliseconds(3000);
            _client.DefaultRequestHeaders.UserAgent.ParseAdd("YunMingChaoFullscreen/1.0");
        }

        internal void Start()
        {
            if (_loop != null || _disposed) return;
            _loop = Task.Run(delegate { return LoopAsync(_cts.Token); });
        }

        internal NetworkMonitorState GetSnapshot()
        {
            lock (_gate)
            {
                NetworkMonitorState s = new NetworkMonitorState();
                s.IsDegraded = _degraded;
                s.LastProbeOk = _lastProbeOk;
                s.LastRttMs = _lastRttMs;
                s.ConsecutiveFailures = _consecutiveFailures;
                s.SuccessCount = _successCount;
                s.FailureCount = _failureCount;
                s.OutageCount = _outageCount;
                s.LastOutageMs = _lastOutageMs;
                s.LastError = _lastError;
                return s;
            }
        }

        private async Task LoopAsync(CancellationToken ct)
        {
            try
            {
                await Task.Delay(1600, ct);
                while (!ct.IsCancellationRequested)
                {
                    await ProbeOnceAsync(ct);
                    bool degraded;
                    lock (_gate) degraded = _degraded;
                    await Task.Delay(degraded ? 1800 : 4500, ct);
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex)
            {
                AppLog.Info("network monitor stopped: " + ex.Message);
            }
        }

        private async Task ProbeOnceAsync(CancellationToken ct)
        {
            Stopwatch sw = Stopwatch.StartNew();
            bool receivedResponse = false;
            string error = "";
            try
            {
                using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Head, ProbeUrl))
                {
                    request.Headers.CacheControl = new CacheControlHeaderValue();
                    request.Headers.CacheControl.NoCache = true;
                    using (HttpResponseMessage response = await _client.SendAsync(
                        request, HttpCompletionOption.ResponseHeadersRead, ct))
                    {
                        receivedResponse = true;
                    }
                }
            }
            catch (TaskCanceledException)
            {
                error = "timeout";
            }
            catch (OperationCanceledException)
            {
                error = "timeout";
            }
            catch (HttpRequestException ex)
            {
                error = ex.Message;
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            sw.Stop();

            long rtt = sw.ElapsedMilliseconds;
            // A response that took longer than 1.8 s is useless for real-time cloud gaming
            // even if it eventually arrived; treat it as a failed quality probe.
            bool ok = receivedResponse && rtt <= 1800;
            if (receivedResponse && !ok && error.Length == 0) error = "slow response";

            NetworkMonitorState snapshot;
            lock (_gate)
            {
                _lastProbeOk = ok;
                _lastRttMs = rtt;
                if (ok)
                {
                    _successCount++;
                    _consecutiveFailures = 0;
                    if (_degraded)
                    {
                        _degraded = false;
                        _outageCount++;
                        _lastOutageMs = Math.Max(0, Stopwatch.GetTimestamp() - _outageStartedTimestamp);
                        _lastOutageMs = (long)(_lastOutageMs * 1000.0 / Stopwatch.Frequency);
                    }
                    _lastError = "";
                }
                else
                {
                    _failureCount++;
                    _consecutiveFailures++;
                    _lastError = error.Length > 0 ? error : "unknown";
                    if (!_degraded && _consecutiveFailures >= 2)
                    {
                        _degraded = true;
                        _outageStartedTimestamp = Stopwatch.GetTimestamp();
                    }
                }
                snapshot = GetSnapshot();
            }

            if (_probeCompleted != null)
            {
                try { _probeCompleted(snapshot); }
                catch { }
            }
        }

        // Warm the OS DNS cache while WebView2 is starting, so its first lookups do not
        // sit behind a cold router DNS round trip. Failures are harmless and ignored.
        internal static void WarmDnsInBackground()
        {
            Task.Run(async delegate
            {
                for (int round = 0; round < 2; round++)
                {
                    List<Task> lookups = new List<Task>();
                    for (int i = 0; i < WarmHosts.Length; i++)
                    {
                        try
                        {
                            Task<IPAddress[]> lookup = Dns.GetHostAddressesAsync(WarmHosts[i]);
                            lookups.Add(lookup);
                        }
                        catch { }
                    }
                    if (lookups.Count > 0)
                    {
                        await Task.WhenAny(Task.WhenAll(lookups), Task.Delay(1800));
                    }
                    if (round == 0) await Task.Delay(250);
                }
            });
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _cts.Cancel(); } catch { }
            try { _client.Dispose(); } catch { }
            try { _cts.Dispose(); } catch { }
        }
    }
}
