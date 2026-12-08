using System.IO;
using NAudio.CoreAudioApi;

namespace Island;

// turns other apps (music, videos) down while talking to Gemini, then restores them.
// The original levels are also written to disk, so if the island is closed or crashes while ducked,
// the next start puts everyone's volume back (otherwise Windows remembers the 12%).
static class Ducker
{
    static readonly Dictionary<uint, float> _saved = [];
    static readonly string File_ = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Island", "duck.txt");

    public static void Duck(float to = 0.12f)
    {
        try
        {
            using var dev = new MMDeviceEnumerator().GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var sessions = dev.AudioSessionManager.Sessions;
            uint me = (uint)Environment.ProcessId;
            for (int i = 0; i < sessions.Count; i++)
            {
                try
                {
                    var s = sessions[i];
                    uint pid = s.GetProcessID;
                    if (pid == 0 || pid == me || s.IsSystemSessionSafe()) continue;
                    float v = s.SimpleAudioVolume.Volume;
                    if (v <= to) continue;
                    if (!_saved.ContainsKey(pid)) _saved[pid] = v;
                    s.SimpleAudioVolume.Volume = to;
                }
                catch { }
            }
            Persist();
        }
        catch { }
    }

    public static void Restore()
    {
        bool had = _saved.Count > 0;
        try
        {
            var en = new MMDeviceEnumerator();
            // every active speaker / headset, not just the current default (it can change while Gemini talks, e.g. Bluetooth connects)
            foreach (var dev in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                try
                {
                    using (dev)
                    {
                        var sessions = dev.AudioSessionManager.Sessions;
                        for (int i = 0; i < sessions.Count; i++)
                        {
                            try
                            {
                                var s = sessions[i];
                                if (_saved.TryGetValue(s.GetProcessID, out var v)) s.SimpleAudioVolume.Volume = v;
                                // an app that started playing while ducked (new browser tab, new process) inherits the 12% Windows remembers for it
                                else if (had && s.GetProcessID != 0 && !s.IsSystemSessionSafe() && Math.Abs(s.SimpleAudioVolume.Volume - DuckLevel) < 0.005f) s.SimpleAudioVolume.Volume = 1f;
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }
        }
        catch { }
        _saved.Clear();
        Persist();
    }

    const float DuckLevel = 0.12f;
    static bool IsSystemSessionSafe(this AudioSessionControl s) { try { return s.IsSystemSoundsSession; } catch { return false; } }

    // at startup: a previous run or upgrade left apps turned down -> bring them back
    public static void RecoverAfterCrash()
    {
        try
        {
            if (File.Exists(File_))
            {
                foreach (var line in File.ReadAllLines(File_))
                {
                    var p = line.Split(' ');
                    if (p.Length == 2 && uint.TryParse(p[0], out var pid) && float.TryParse(p[1], System.Globalization.CultureInfo.InvariantCulture, out var v))
                        _saved[pid] = v;
                }
                Restore();
            }
            // anything still sitting at exactly the duck level (process restarted with a new id, or reopened after upgrade) goes back to full
            foreach (var dev in new MMDeviceEnumerator().EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                try
                {
                    using (dev)
                    {
                        var sessions = dev.AudioSessionManager.Sessions;
                        for (int i = 0; i < sessions.Count; i++)
                        {
                            try
                            {
                                var s = sessions[i];
                                if (s.GetProcessID != 0 && !s.IsSystemSessionSafe() && Math.Abs(s.SimpleAudioVolume.Volume - DuckLevel) < 0.005f)
                                    s.SimpleAudioVolume.Volume = 1f;
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }
        }
        catch { }
        try { File.Delete(File_); } catch { }
    }

    static void Persist()
    {
        try
        {
            if (_saved.Count == 0) { File.Delete(File_); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
            File.WriteAllLines(File_, _saved.Select(kv => $"{kv.Key} {kv.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}"));
        }
        catch { }
    }
}
