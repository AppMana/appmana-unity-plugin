using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace AppManaPublic.Editor
{
    public class WebGL
    {
        internal sealed class BuildMetadata
        {
            public string Release;
            public string CompanyName;
            public string ProductName;
            public string ProductVersion;
            public string UnityVersion;
            public string[] GraphicsAPIs;
        }

        public static void BuildScript()
        {
            var output = ResolveOutputPath(Environment.GetCommandLineArgs());
            var previousCompression = PlayerSettings.WebGL.compressionFormat;
            var previousFallback = PlayerSettings.WebGL.decompressionFallback;
            var previousHashedNames = PlayerSettings.WebGL.nameFilesAsHashes;

            try
            {
                if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.WebGL)
                {
                    EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.WebGL, BuildTarget.WebGL);
                }

                PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
                PlayerSettings.WebGL.decompressionFallback = false;
                PlayerSettings.WebGL.nameFilesAsHashes = false;

                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    locationPathName = output,
                    scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path)
                        .ToArray(),
                    targetGroup = BuildTargetGroup.WebGL,
                    target = BuildTarget.WebGL,
                    options = BuildOptions.None
                });
                if (report.summary.result != BuildResult.Succeeded)
                {
                    throw new BuildFailedException($"Unity Web build failed with result {report.summary.result}");
                }

                var buildDirectory = Path.Combine(output, "Build");
                var invalid = FindInvalidArtifacts(buildDirectory);
                if (invalid.Length != 0)
                {
                    throw new BuildFailedException(
                        "Unity Web build did not produce one non-empty AppMana release artifact for each suffix: " +
                        string.Join(", ", invalid));
                }

                WriteBuildManifest(output, new BuildMetadata
                {
                    Release = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture),
                    CompanyName = PlayerSettings.companyName,
                    ProductName = PlayerSettings.productName,
                    ProductVersion = PlayerSettings.bundleVersion,
                    UnityVersion = Application.unityVersion,
                    GraphicsAPIs = PlayerSettings.GetGraphicsAPIs(BuildTarget.WebGL)
                        .Select(api => api.ToString())
                        .ToArray()
                });
            }
            finally
            {
                PlayerSettings.WebGL.compressionFormat = previousCompression;
                PlayerSettings.WebGL.decompressionFallback = previousFallback;
                PlayerSettings.WebGL.nameFilesAsHashes = previousHashedNames;
            }
        }

        internal static string WriteBuildManifest(string outputDirectory, BuildMetadata metadata)
        {
            var buildDirectory = Path.Combine(outputDirectory, "Build");
            var buildFiles = Directory.Exists(buildDirectory)
                ? Directory.GetFiles(buildDirectory).OrderBy(Path.GetFileName, StringComparer.Ordinal).ToArray()
                : Array.Empty<string>();

            var dataFile = FindSingleArtifact(buildFiles, ".data.br");
            var frameworkFile = FindSingleArtifact(buildFiles, ".framework.js.br");
            var wasmFile = FindSingleArtifact(buildFiles, ".wasm.br");
            var loaderFile = FindOptionalSingleArtifact(buildFiles, ".loader.js");

            var prefix = Path.GetFileName(wasmFile);
            prefix = prefix.Substring(0, prefix.Length - ".wasm.br".Length);
            var loaderRelative = loaderFile != null
                ? $"Build/{Path.GetFileName(loaderFile)}"
                : $"Build/{prefix}.loader.js";
            var frameworkRelative = $"Build/{Path.GetFileName(frameworkFile)}";
            var dataRelative = $"Build/{Path.GetFileName(dataFile)}";
            var wasmRelative = $"Build/{Path.GetFileName(wasmFile)}";

            var buffer = new byte[65536];
            var fileRecords = new List<(string relativePath, long size, long decodedSize, string sha256, string contentEncoding)>();

            var trackedPaths = new List<string>(buildFiles);
            var streamingAssetsDir = Path.Combine(outputDirectory, "StreamingAssets");
            if (Directory.Exists(streamingAssetsDir))
            {
                trackedPaths.AddRange(
                    Directory.GetFiles(streamingAssetsDir, "*", SearchOption.AllDirectories)
                        .OrderBy(p => p, StringComparer.Ordinal));
            }

            var encodedByRelative = new Dictionary<string, long>(StringComparer.Ordinal);
            var decodedByRelative = new Dictionary<string, long>(StringComparer.Ordinal);

            foreach (var fullPath in trackedPaths)
            {
                var relativePath = GetRelativePosixPath(outputDirectory, fullPath);
                var encodedSize = new FileInfo(fullPath).Length;
                var contentEncoding = DetectContentEncoding(relativePath);
                var decodedSize = ComputeDecodedSize(fullPath, contentEncoding, encodedSize, buffer);
                var sha256 = ComputeSha256Hex(fullPath, buffer);

                encodedByRelative[relativePath] = encodedSize;
                decodedByRelative[relativePath] = decodedSize;
                fileRecords.Add((relativePath, encodedSize, decodedSize, sha256, contentEncoding));
            }

            long wasmEncoded = GetOrDefault(encodedByRelative, wasmRelative);
            long dataEncoded = GetOrDefault(encodedByRelative, dataRelative);
            long frameworkEncoded = GetOrDefault(encodedByRelative, frameworkRelative);
            long loaderEncoded = GetOrDefault(encodedByRelative, loaderRelative);
            long totalEncoded = wasmEncoded + dataEncoded + frameworkEncoded + loaderEncoded;

            long wasmDecoded = GetOrDefault(decodedByRelative, wasmRelative);
            long dataDecoded = GetOrDefault(decodedByRelative, dataRelative);
            long frameworkDecoded = GetOrDefault(decodedByRelative, frameworkRelative);
            long loaderDecoded = GetOrDefault(decodedByRelative, loaderRelative);
            long totalDecoded = wasmDecoded + dataDecoded + frameworkDecoded + loaderDecoded;

            var release = string.IsNullOrEmpty(metadata?.Release)
                ? DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture)
                : metadata.Release;
            var graphicsApis = metadata?.GraphicsAPIs ?? Array.Empty<string>();

            var sb = new StringBuilder(2048);
            sb.Append("{\n");
            sb.Append("  \"schemaVersion\": 1,\n");
            AppendStringProperty(sb, 2, "release", release, true);
            AppendStringProperty(sb, 2, "companyName", metadata?.CompanyName ?? string.Empty, true);
            AppendStringProperty(sb, 2, "productName", metadata?.ProductName ?? string.Empty, true);
            AppendStringProperty(sb, 2, "productVersion", metadata?.ProductVersion ?? string.Empty, true);
            AppendStringProperty(sb, 2, "unityVersion", metadata?.UnityVersion ?? string.Empty, true);
            AppendStringProperty(sb, 2, "compression", "br", true);

            sb.Append("  \"graphicsAPIs\": [");
            for (var i = 0; i < graphicsApis.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                AppendJsonString(sb, graphicsApis[i]);
            }
            sb.Append("],\n");

            sb.Append("  \"build\": {\n");
            AppendStringProperty(sb, 4, "loaderUrl", loaderRelative, true);
            AppendStringProperty(sb, 4, "frameworkUrl", frameworkRelative, true);
            AppendStringProperty(sb, 4, "dataUrl", dataRelative, true);
            AppendStringProperty(sb, 4, "codeUrl", wasmRelative, true);
            AppendStringProperty(sb, 4, "streamingAssetsUrl", "StreamingAssets", false);
            sb.Append("  },\n");

            AppendBundleSizesObject(sb, "encodedSizes", wasmEncoded, dataEncoded, frameworkEncoded, loaderEncoded, totalEncoded, true);
            AppendBundleSizesObject(sb, "decodedSizes", wasmDecoded, dataDecoded, frameworkDecoded, loaderDecoded, totalDecoded, true);
            AppendBundleSizesObject(sb, "sizes", wasmDecoded, dataDecoded, frameworkDecoded, loaderDecoded, totalDecoded, true);

            sb.Append("  \"files\": {");
            if (fileRecords.Count > 0)
            {
                sb.Append('\n');
                for (var i = 0; i < fileRecords.Count; i++)
                {
                    var rec = fileRecords[i];
                    sb.Append("    ");
                    AppendJsonString(sb, rec.relativePath);
                    sb.Append(": {\n");
                    AppendLongProperty(sb, 6, "size", rec.size, true);
                    AppendLongProperty(sb, 6, "decodedSize", rec.decodedSize, true);
                    if (!string.IsNullOrEmpty(rec.contentEncoding))
                    {
                        AppendStringProperty(sb, 6, "sha256", rec.sha256, true);
                        AppendStringProperty(sb, 6, "contentEncoding", rec.contentEncoding, false);
                    }
                    else
                    {
                        AppendStringProperty(sb, 6, "sha256", rec.sha256, false);
                    }
                    sb.Append("    }");
                    if (i < fileRecords.Count - 1) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append("  }\n");
            }
            else
            {
                sb.Append("}\n");
            }
            sb.Append("}\n");

            var manifestPath = Path.Combine(outputDirectory, "build.json");
            File.WriteAllText(manifestPath, sb.ToString(), new UTF8Encoding(false));
            return manifestPath;
        }

        private static string FindSingleArtifact(string[] files, string suffix)
        {
            var matches = files.Where(path =>
                Path.GetFileName(path).EndsWith(suffix, StringComparison.Ordinal) &&
                new FileInfo(path).Length > 0).ToArray();
            if (matches.Length != 1)
            {
                throw new BuildFailedException($"Expected one non-empty *{suffix} artifact, found {matches.Length}");
            }
            return matches[0];
        }

        private static string FindOptionalSingleArtifact(string[] files, string suffix)
        {
            var matches = files.Where(path =>
                Path.GetFileName(path).EndsWith(suffix, StringComparison.Ordinal) &&
                new FileInfo(path).Length > 0).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        private static string GetRelativePosixPath(string rootDir, string fullPath)
        {
            var normalizedRoot = Path.GetFullPath(rootDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var normalizedFull = Path.GetFullPath(fullPath);
            if (normalizedFull.StartsWith(normalizedRoot, StringComparison.Ordinal))
            {
                return normalizedFull.Substring(normalizedRoot.Length).Replace('\\', '/');
            }
            return Path.GetFileName(fullPath);
        }

        private static string DetectContentEncoding(string relativePath)
        {
            if (relativePath.EndsWith(".br", StringComparison.Ordinal)) return "br";
            if (relativePath.EndsWith(".gz", StringComparison.Ordinal)) return "gzip";
            return null;
        }

        internal static long ComputeDecodedSize(string filePath, string contentEncoding, long encodedSize, byte[] buffer)
        {
            if (contentEncoding == "br")
            {
#if NETSTANDARD2_1_OR_GREATER || NET5_0_OR_GREATER || UNITY_2021_2_OR_NEWER
                using (var fileStream = File.OpenRead(filePath))
                using (var brotli = new BrotliStream(fileStream, CompressionMode.Decompress))
                {
                    long total = 0;
                    int read;
                    while ((read = brotli.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        total += read;
                    }
                    return total;
                }
#else
                return encodedSize;
#endif
            }

            if (contentEncoding == "gzip")
            {
                using (var fileStream = File.OpenRead(filePath))
                using (var gzip = new GZipStream(fileStream, CompressionMode.Decompress))
                {
                    long total = 0;
                    int read;
                    while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        total += read;
                    }
                    return total;
                }
            }

            return encodedSize;
        }

        private static string ComputeSha256Hex(string filePath, byte[] buffer)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(filePath))
            {
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    sha.TransformBlock(buffer, 0, read, null, 0);
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                var hash = sha.Hash;
                var hex = new StringBuilder(hash.Length * 2);
                for (var i = 0; i < hash.Length; i++)
                {
                    hex.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }
                return hex.ToString();
            }
        }

        private static long GetOrDefault(Dictionary<string, long> map, string key)
        {
            return map.TryGetValue(key, out var val) ? val : 0L;
        }

        private static void AppendBundleSizesObject(
            StringBuilder sb,
            string propertyName,
            long wasm,
            long data,
            long framework,
            long loader,
            long total,
            bool trailingComma)
        {
            sb.Append("  \"").Append(propertyName).Append("\": {\n");
            AppendLongProperty(sb, 4, "wasm", wasm, true);
            AppendLongProperty(sb, 4, "data", data, true);
            AppendLongProperty(sb, 4, "framework", framework, true);
            AppendLongProperty(sb, 4, "loader", loader, true);
            AppendLongProperty(sb, 4, "total", total, false);
            sb.Append("  }").Append(trailingComma ? ",\n" : "\n");
        }

        private static void AppendStringProperty(StringBuilder sb, int indent, string key, string value, bool trailingComma)
        {
            sb.Append(' ', indent);
            AppendJsonString(sb, key);
            sb.Append(": ");
            AppendJsonString(sb, value ?? string.Empty);
            sb.Append(trailingComma ? ",\n" : "\n");
        }

        private static void AppendLongProperty(StringBuilder sb, int indent, string key, long value, bool trailingComma)
        {
            sb.Append(' ', indent);
            AppendJsonString(sb, key);
            sb.Append(": ");
            sb.Append(value.ToString(CultureInfo.InvariantCulture));
            sb.Append(trailingComma ? ",\n" : "\n");
        }

        private static void AppendJsonString(StringBuilder sb, string value)
        {
            sb.Append('"');
            if (!string.IsNullOrEmpty(value))
            {
                for (var i = 0; i < value.Length; i++)
                {
                    var c = value[i];
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < 0x20)
                            {
                                sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            }
                            else
                            {
                                sb.Append(c);
                            }
                            break;
                    }
                }
            }
            sb.Append('"');
        }

        internal static string[] FindInvalidArtifacts(string buildDirectory)
        {
            var required = new[] { "data.br", "framework.js.br", "wasm.br" };
            if (!Directory.Exists(buildDirectory))
            {
                return required;
            }

            var files = Directory.GetFiles(buildDirectory);
            return required.Where(suffix => files.Count(path =>
                Path.GetFileName(path).EndsWith($".{suffix}", StringComparison.Ordinal) &&
                new FileInfo(path).Length > 0) != 1).ToArray();
        }

        internal static string ResolveOutputPath(string[] args)
        {
            for (var i = 0; i < args.Length; i++)
            {
                const string prefix = "--output=";
                if (args[i].StartsWith(prefix, StringComparison.Ordinal))
                {
                    return Path.GetFullPath(args[i].Substring(prefix.Length));
                }

                if (args[i] == "--output" && i + 1 < args.Length)
                {
                    return Path.GetFullPath(args[i + 1]);
                }
            }

            return Path.GetFullPath(
                $"{Application.dataPath}/../build/{BuildTarget.WebGL}/{Application.productName}");
        }
    }
}
