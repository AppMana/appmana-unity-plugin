mergeInto(LibraryManager.library, {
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
        }
      });
    }
  }
});
