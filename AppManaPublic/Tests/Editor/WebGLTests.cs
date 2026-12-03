using System.IO;
using System.IO.Compression;
using System.Text;
using NUnit.Framework;

namespace AppManaPublic.Editor.Tests
{
    public class WebGLTests
    {
        [Test]
        public void AcceptsExplicitOutputBasenameThatDiffersFromProductName()
        {
            var buildDirectory = CreateBuildDirectory();
            try
            {
                File.WriteAllText(Path.Combine(buildDirectory, "Dinky.data.br"), "data");
                File.WriteAllText(Path.Combine(buildDirectory, "Dinky.framework.js.br"), "framework");
                File.WriteAllText(Path.Combine(buildDirectory, "Dinky.wasm.br"), "wasm");

                Assert.That(WebGL.FindInvalidArtifacts(buildDirectory), Is.Empty);
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(buildDirectory), true);
            }
        }

        [Test]
        public void RejectsMissingReleaseArtifact()
        {
            var buildDirectory = CreateBuildDirectory();
            try
            {
                File.WriteAllText(Path.Combine(buildDirectory, "Dinky.data.br"), "data");
                File.WriteAllText(Path.Combine(buildDirectory, "Dinky.wasm.br"), "wasm");

                Assert.That(WebGL.FindInvalidArtifacts(buildDirectory), Is.EqualTo(new[] { "framework.js.br" }));
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(buildDirectory), true);
            }
        }

        [Test]
        public void WritesBuildManifestWithExactEncodedAndDecodedBrotliSizes()
        {
            var buildDirectory = CreateBuildDirectory();
            var root = Path.GetDirectoryName(buildDirectory);
            try
            {
                var rawLoader = Encoding.UTF8.GetBytes("function createUnityInstance() {}");
                var rawFramework = Encoding.UTF8.GetBytes(new string('F', 1200));
                var rawData = Encoding.UTF8.GetBytes(new string('D', 4096));
                var rawWasm = Encoding.UTF8.GetBytes(new string('W', 8192));

                File.WriteAllBytes(Path.Combine(buildDirectory, "Elemental.loader.js"), rawLoader);
                WriteBrotli(Path.Combine(buildDirectory, "Elemental.framework.js.br"), rawFramework);
                WriteBrotli(Path.Combine(buildDirectory, "Elemental.data.br"), rawData);
                WriteBrotli(Path.Combine(buildDirectory, "Elemental.wasm.br"), rawWasm);

                var manifestPath = WebGL.WriteBuildManifest(root, new WebGL.BuildMetadata
                {
                    Release = "20261124T010804000Z",
                    CompanyName = "AppMana",
                    ProductName = "Elemental",
                    ProductVersion = "1.2.3",
                    UnityVersion = "6000.3.10f1",
                    GraphicsAPIs = new[] { "WebGPU", "OpenGLES3" }
                });

                var json = File.ReadAllText(manifestPath, Encoding.UTF8);
                Assert.That(json, Does.Contain("\"schemaVersion\": 1"));
                Assert.That(json, Does.Contain("\"release\": \"20261124T010804000Z\""));
                Assert.That(json, Does.Contain("\"compression\": \"br\""));
                Assert.That(json, Does.Contain("\"graphicsAPIs\": [\"WebGPU\", \"OpenGLES3\"]"));
                Assert.That(json, Does.Contain("\"loaderUrl\": \"Build/Elemental.loader.js\""));
                Assert.That(json, Does.Contain("\"codeUrl\": \"Build/Elemental.wasm.br\""));
                Assert.That(json, Does.Contain("\"streamingAssetsUrl\": \"StreamingAssets\""));
                Assert.That(json, Does.Contain($"\"wasm\": {rawWasm.Length}"));
                Assert.That(json, Does.Contain($"\"data\": {rawData.Length}"));
                Assert.That(json, Does.Contain($"\"framework\": {rawFramework.Length}"));
                Assert.That(json, Does.Contain($"\"loader\": {rawLoader.Length}"));
                var expectedDecodedTotal = rawWasm.Length + rawData.Length + rawFramework.Length + rawLoader.Length;
                Assert.That(json, Does.Contain($"\"total\": {expectedDecodedTotal}"));
                Assert.That(json, Does.Contain("\"contentEncoding\": \"br\""));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        private static void WriteBrotli(string path, byte[] payload)
        {
#if NETSTANDARD2_1_OR_GREATER || NET5_0_OR_GREATER || UNITY_2021_2_OR_NEWER
            using (var file = File.Create(path))
            using (var brotli = new BrotliStream(file, System.IO.Compression.CompressionLevel.Fastest))
            {
                brotli.Write(payload, 0, payload.Length);
            }
#else
            File.WriteAllBytes(path, payload);
#endif
        }

        private static string CreateBuildDirectory()
        {
            var root = Path.Combine(Path.GetTempPath(), $"appmana-webgl-{System.Guid.NewGuid():N}");
            var buildDirectory = Path.Combine(root, "Build");
            Directory.CreateDirectory(buildDirectory);
            return buildDirectory;
        }
    }
}
