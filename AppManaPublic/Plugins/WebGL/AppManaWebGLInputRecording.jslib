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
  }
});
