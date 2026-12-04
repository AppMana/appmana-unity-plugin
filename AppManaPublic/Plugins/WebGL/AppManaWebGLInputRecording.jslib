mergeInto(LibraryManager.library, {
  AppManaGameplayEvent: function(namePtr, fieldsPtr) {
    var observed = performance.now();
    var emit = window.__appmanaGameplayEvent;
    if (!emit) return 0;
    try { return emit(UTF8ToString(namePtr), JSON.parse(UTF8ToString(fieldsPtr)), observed) ? 1 : 0; }
    catch (error) { return 0; }
  },
  AppManaInputClockNow: function() { return performance.now(); },
  AppManaInputClockSync: function(id, segment, rawSeconds, before, reason) {
    var after = performance.now();
    var emit = window.__appmanaGameplayEvent;
    if (!emit) return;
    // Sample outside the bracket. Coarsened clocks can stay flat for the entire sample.
    var previous = after, step = Infinity;
    for (var i = 0; i < 128; i++) {
      var tick = performance.now();
      if (tick > previous) step = Math.min(step, tick - previous);
      previous = tick;
    }
    var fields = {
      recording_id: UTF8ToString(id), segment: segment, raw_seconds: rawSeconds,
      bracket_ms: after - before, reason: UTF8ToString(reason)
    };
    if (isFinite(step)) fields.observed_clock_step_ms = step;
    emit("input.clock_sync", fields, (before + after) / 2);
  },

  AppManaWebGLInputRecordingEnabled: function () {
    return (typeof window !== "undefined" && window.__appmanaWebGLInputRecording && window.__appmanaWebGLInputRecording.enabled) ? 1 : 0;
  },
  AppManaWebGLPublishInputSegment: function (recordingIdPtr, index, inputBase64Ptr, framesJsonPtr) {
    if (typeof window === "undefined" || !window.__appmanaWebGLInputRecording || typeof window.__appmanaWebGLInputRecording.onSegment !== "function") {
      return;
    }
    window.__appmanaWebGLInputRecording.onSegment(
      UTF8ToString(recordingIdPtr),
      index,
      UTF8ToString(inputBase64Ptr),
      UTF8ToString(framesJsonPtr)
    );
  },
  AppManaWebGLFinalizeInputRecording: function (recordingIdPtr, metadataJsonPtr) {
    if (typeof window === "undefined" || !window.__appmanaWebGLInputRecording || typeof window.__appmanaWebGLInputRecording.onFinalize !== "function") {
      return;
    }
    window.__appmanaWebGLInputRecording.onFinalize(
      UTF8ToString(recordingIdPtr),
      UTF8ToString(metadataJsonPtr)
    );
  },
  AppManaWebGLRegisterLifecycleHooks: function (gameObjectNamePtr) {
    if (typeof window === "undefined" || window.__appmanaWebGLInputLifecycleBound) {
      return;
    }
    var targetName = UTF8ToString(gameObjectNamePtr);
    window.__appmanaWebGLInputLifecycleBound = true;
    var notifyFlush = function (reason) {
      try {
        if (typeof SendMessage === "function") {
          SendMessage(targetName, "OnBrowserPageFlush", reason);
        } else if (typeof Module !== "undefined" && typeof Module.SendMessage === "function") {
          Module.SendMessage(targetName, "OnBrowserPageFlush", reason);
        }
      } catch (e) {}
    };
    window.addEventListener("pagehide", function () {
      notifyFlush("session_closed");
    });
    if (typeof document !== "undefined") {
      document.addEventListener("visibilitychange", function () {
        if (document.visibilityState === "hidden") {
          notifyFlush("visibility_hidden");
        } else {
          notifyFlush("visibility_visible");
        }
      });
    }
  }
});
