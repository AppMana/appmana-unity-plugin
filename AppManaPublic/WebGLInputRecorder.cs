#if UNITY_WEBGL && UNITY_INPUTSYSTEM && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace AppManaPublic.Recording
{
  /// <summary>
  /// Single-threaded Unity InputEventTrace recorder for WebGL builds.
  /// Emits schemaVersion 1 .inputtrace + .frames.json chunks to the browser host bridge
  /// so WebGL sessions produce the same replayable input traces as streamed sessions.
  /// </summary>
  public sealed class WebGLInputRecorder : MonoBehaviour
  {
    private const int BufferBytes = 512 * 1024;
    private const double SegmentSeconds = 10.0;
    private const int MaxSeconds = 1800;
    private const long MaxBytes = 16L * 1024 * 1024;

    [DllImport("__Internal")]
    private static extern int AppManaWebGLInputRecordingEnabled();

    [DllImport("__Internal")]
    private static extern void AppManaWebGLPublishInputSegment(string recordingId, int index, string inputBase64, string framesJson);

    [DllImport("__Internal")]
    private static extern void AppManaWebGLFinalizeInputRecording(string recordingId, string metadataJson);

    [DllImport("__Internal")]
    private static extern void AppManaWebGLRegisterLifecycleHooks(string gameObjectName);

    private string recordingId;
    private InputEventTrace trace;
    private readonly List<string> frameSamples = new List<string>(512);
    private int lastSampledFrame = -1;
    private double startedRealtime;
    private double lastRotationRealtime;
    private int sequence;
    private long totalBytes;
    private bool overflow;
    private bool stopped;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
      try
      {
        if (AppManaWebGLInputRecordingEnabled() == 0) return;
      }
      catch
      {
        return;
      }
      var go = new GameObject("AppManaWebGLInputRecorder");
      DontDestroyOnLoad(go);
      go.AddComponent<WebGLInputRecorder>();
    }

    private void OnEnable()
    {
      recordingId = Guid.NewGuid().ToString("N");
      startedRealtime = Time.realtimeSinceStartupAsDouble;
      lastRotationRealtime = startedRealtime;
      lastSampledFrame = -1;
      StartSegment();
      InputSystem.onAfterUpdate += OnAfterInputUpdate;
      try
      {
        AppManaWebGLRegisterLifecycleHooks(gameObject.name);
      }
      catch
      {
        // Older host shells without lifecycle bridge continue to flush on segment boundaries.
      }
    }

    [DllImport("__Internal")]
    private static extern double AppManaInputClockNow();

    [DllImport("__Internal")]
    private static extern void AppManaInputClockSync(string id, int index, double rawSeconds, double before, string reason);

    private double nextClockSync;

    private void SyncClock(string reason)
    {
      var before = AppManaInputClockNow();
      // A header constructed with raw time zero reads back the negative runtime offset.
      var rawZero = new InputEvent(default, 0, 0, 0);
      var rawSeconds = InputState.currentTime - rawZero.time;
      AppManaInputClockSync(recordingId, sequence, rawSeconds, before, reason);
      nextClockSync = Time.realtimeSinceStartupAsDouble + 5;
    }

    private void StartSegment()
    {
      trace = new InputEventTrace(BufferBytes) { recordFrameMarkers = true };
      trace.onFilterEvent = (input, device) =>
      {
        if (device == null && input.type != InputEventTrace.FrameMarkerEvent) return false;
        if (trace.totalEventSizeInBytes + input.sizeInBytes + 64 >= BufferBytes)
        {
          overflow = true;
          return false;
        }
        return true;
      };
      trace.Enable();
      SyncClock("segment_start");
    }

    private void OnAfterInputUpdate()
    {
      if (stopped) return;
      var frame = Time.frameCount;
      if (frame == lastSampledFrame) return;
      lastSampledFrame = frame;
      if (frameSamples.Count < 4096)
      {
        frameSamples.Add(
          "{\"inputUpdate\":\"" + InputState.currentUpdateType +
          "\",\"frame\":" + frame +
          ",\"realtime\":" + Time.realtimeSinceStartupAsDouble.ToString("R", System.Globalization.CultureInfo.InvariantCulture) +
          ",\"fixedTime\":" + Time.fixedTimeAsDouble.ToString("R", System.Globalization.CultureInfo.InvariantCulture) +
          ",\"monotonicTicks\":" + Stopwatch.GetTimestamp() + "}"
        );
      }
      else
      {
        overflow = true;
      }
    }

    private void Update()
    {
      if (trace != null && Time.realtimeSinceStartupAsDouble >= nextClockSync) SyncClock("periodic");
      if (stopped) return;
      var elapsed = Time.realtimeSinceStartupAsDouble - startedRealtime;
      if (overflow) { StopAndFinalize("input_overflow"); return; }
      if (elapsed >= MaxSeconds) { StopAndFinalize("time_limit"); return; }
      if (Time.realtimeSinceStartupAsDouble - lastRotationRealtime >= SegmentSeconds || (trace != null && trace.totalEventSizeInBytes >= BufferBytes / 2))
      {
        FlushSegment(restart: true);
      }
    }

    private void FlushSegment(bool restart)
    {
      if (trace == null) return;
      trace.Disable();
      byte[] inputBytes;
      using (var ms = new MemoryStream())
      {
        trace.WriteTo(ms);
        inputBytes = ms.ToArray();
      }
      trace.Dispose();
      trace = null;

      var framesJson = "[" + string.Join(",", frameSamples) + "]";
      frameSamples.Clear();
      totalBytes += inputBytes.Length + framesJson.Length;
      if (totalBytes > MaxBytes)
      {
        StopAndFinalize("byte_limit");
        return;
      }

      if (inputBytes.Length >= 32)
      {
        AppManaWebGLPublishInputSegment(recordingId, sequence++, Convert.ToBase64String(inputBytes), framesJson);
      }
      lastRotationRealtime = Time.realtimeSinceStartupAsDouble;
      if (restart && !stopped) StartSegment();
    }

    public void OnBrowserPageFlush(string reason)
    {
      if (reason == "visibility_visible")
      {
        if (trace != null) SyncClock("resume");
        return;
      }
      if (stopped) return;
      if (string.Equals(reason, "visibility_hidden", StringComparison.Ordinal))
      {
        FlushSegment(restart: true);
        return;
      }
      StopAndFinalize(string.IsNullOrEmpty(reason) ? "session_closed" : reason);
    }

    public void StopAndFinalize(string stopReason)
    {
      if (stopped) return;
      stopped = true;
      InputSystem.onAfterUpdate -= OnAfterInputUpdate;
      FlushSegment(restart: false);
      var duration = Math.Max(0.0, Time.realtimeSinceStartupAsDouble - startedRealtime);
      var meta = "{\"schemaVersion\":1,\"recordingId\":\"" + recordingId +
        "\",\"unityVersion\":\"" + EscapeJson(Application.unityVersion) +
        "\",\"inputSystemVersion\":\"" + EscapeJson(InputSystem.version.ToString()) +
        "\",\"durationSeconds\":" + duration.ToString("R", System.Globalization.CultureInfo.InvariantCulture) +
        ",\"stopReason\":\"" + EscapeJson(stopReason ?? "session_closed") + "\"}";
      AppManaWebGLFinalizeInputRecording(recordingId, meta);
    }

    private static string EscapeJson(string value)
    {
      if (string.IsNullOrEmpty(value)) return "";
      return value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "");
    }

    private void OnApplicationQuit() => StopAndFinalize("session_closed");
    private void OnDestroy() => StopAndFinalize("session_closed");
  }
}
#endif
