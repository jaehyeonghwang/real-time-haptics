using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// Writes one CSV row per analysis frame (and one per grab / release event) for later analysis.
    /// Files go to {persistentDataPath}/HapticLensLogs/ unless an absolute folder is given.
    /// </summary>
    public class HapticLensRecorder : MonoBehaviour
    {
        public bool recordOnStart = true;
        [Tooltip("Free-form participant / session id, written into the file name and every row.")]
        public string sessionId = "P00";
        [Tooltip("Experimental condition label written into every row.")]
        public string condition = "default";
        [Tooltip("Empty = Application.persistentDataPath/HapticLensLogs")]
        public string folder = "";

        StreamWriter _writer;
        readonly StringBuilder _sb = new StringBuilder(256);
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public bool IsRecording => _writer != null;
        public string CurrentPath { get; private set; }

        void Start()
        {
            if (recordOnStart) Begin();
        }

        [ContextMenu("Begin Recording")]
        public void Begin()
        {
            End();
            string dir = string.IsNullOrEmpty(folder) ? Path.Combine(Application.persistentDataPath, "HapticLensLogs") : folder;
            Directory.CreateDirectory(dir);
            CurrentPath = Path.Combine(dir, $"hapticlens_{Sanitize(sessionId)}_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
            _writer = new StreamWriter(CurrentPath, false, new UTF8Encoding(false), 1 << 16);
            _writer.WriteLine("kind,session,condition,tick,capture_time,deliver_time,latency_ms,object,grasp,activation_type," +
                              "activation,hand,roi_x,roi_y,roi_w,roi_h,frame_mean,frame_max,frame_min,roi_mean,norm_min,norm_range," +
                              "signal,envelope,derivative,frequency_hz,amplitude,note");
            Debug.Log($"[HapticLens] Recording to {CurrentPath}");
        }

        [ContextMenu("End Recording")]
        public void End()
        {
            if (_writer == null) return;
            _writer.Flush();
            _writer.Dispose();
            _writer = null;
        }

        public void LogFrame(in HapticFrame f, in MotionStats s, RectInt roi, MotionSignalExtractor x, HapticLensTarget target,
            string note = "")
        {
            if (_writer == null) return;
            _sb.Clear();
            _sb.Append("frame,").Append(Csv(sessionId)).Append(',').Append(Csv(condition)).Append(',');
            _sb.Append(f.tick).Append(',');
            _sb.Append(f.captureTime.ToString("F6", Inv)).Append(',');
            _sb.Append(f.deliverTime.ToString("F6", Inv)).Append(',');
            _sb.Append(((f.deliverTime - f.captureTime) * 1000.0).ToString("F2", Inv)).Append(',');
            _sb.Append(Csv(target != null ? target.displayName : "")).Append(',');
            _sb.Append(target != null ? target.grasp.ToString() : "").Append(',');
            _sb.Append(target != null ? target.activation.ToString() : "").Append(',');
            _sb.Append(F(target != null ? target.Activation : 0f)).Append(',');
            _sb.Append(f.hand).Append(',');
            _sb.Append(roi.x).Append(',').Append(roi.y).Append(',').Append(roi.width).Append(',').Append(roi.height).Append(',');
            _sb.Append(F(s.pixelCount > 0 ? s.sumMag / s.pixelCount : 0f)).Append(',');
            _sb.Append(F(s.maxMag)).Append(',').Append(F(s.minMag)).Append(',');
            _sb.Append(F(s.roiCount > 0 ? s.roiSumMag / s.roiCount : 0f)).Append(',');
            _sb.Append(F(x.WindowMin)).Append(',').Append(F(x.Range)).Append(',');
            _sb.Append(F(f.signal)).Append(',').Append(F(f.envelope)).Append(',').Append(F(f.derivative)).Append(',');
            _sb.Append(F(f.frequencyHz)).Append(',').Append(F(f.amplitude)).Append(',');
            _sb.Append(Csv(note));
            _writer.WriteLine(_sb.ToString());
        }

        public void LogEvent(string kind, string objectName, HapticHand hand, string note = "")
        {
            if (_writer == null) return;
            double t = Time.realtimeSinceStartupAsDouble;
            _writer.WriteLine($"{kind},{Csv(sessionId)},{Csv(condition)},,{t.ToString("F6", Inv)},,,{Csv(objectName)},,,,{hand},,,,,,,,,,,,,,,,{Csv(note)}");
        }

        /// <summary>
        /// GatedHybrid output row (one per hand and rendered frame with sound). Column reuse: capture_time = time,
        /// signal = screen tail, envelope = engine onset, derivative = gate (0..1), frequency_hz / amplitude = sent
        /// values, note = which part dominates ("engine" / "screen").
        /// </summary>
        public void LogOutput(HapticHand hand, HapticLensTarget target, float amplitude, float frequencyHz,
            float onset, float gate, float tail, string source)
        {
            if (_writer == null) return;
            double t = Time.realtimeSinceStartupAsDouble;
            _sb.Clear();
            _sb.Append("output,").Append(Csv(sessionId)).Append(',').Append(Csv(condition)).Append(',');
            _sb.Append(Time.frameCount).Append(',').Append(t.ToString("F6", Inv)).Append(",,,");
            _sb.Append(Csv(target != null ? target.displayName : "")).Append(",,,");
            _sb.Append(F(target != null ? target.Activation : 0f)).Append(',').Append(hand).Append(',');
            _sb.Append(",,,,,,,,,,"); // roi x/y/w/h, frame mean/max/min, roi mean, norm min/range
            _sb.Append(F(tail)).Append(',').Append(F(onset)).Append(',').Append(F(gate)).Append(',');
            _sb.Append(F(frequencyHz)).Append(',').Append(F(amplitude)).Append(',').Append(source);
            _writer.WriteLine(_sb.ToString());
        }

        /// <summary>Adds a free-form marker row (trial start, stimulus id ...).</summary>
        public void Mark(string note) => LogEvent("marker", "", HapticHand.None, note);

        static string F(float v) => v.ToString("G6", Inv);
        static string Csv(string s) => string.IsNullOrEmpty(s) ? "" : (s.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s);
        static string Sanitize(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }

        void OnDisable() => End();
        void OnApplicationQuit() => End();
    }
}
