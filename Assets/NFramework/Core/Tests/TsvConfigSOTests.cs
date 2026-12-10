using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NFramework.Core.Tests
{
    public class TsvConfigSOTests
    {
        private const string SAMPLE_TSV =
            "Item ID\tItem Name\t_price\tIsAvailable\tRarity\tAttributes\n" +
            "101\tIron Sword\t19.5\ttrue\tRare\tsharp,heavy\n" +
            "102\tHealth Potion\t5\tfalse\tCommon\theal\n";

        private string _tempDir;
        private SampleItemTableSO _table;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), $"NFramework_TsvTests_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_tempDir);

            _table = ScriptableObject.CreateInstance<SampleItemTableSO>();
            _table.name = "TestSampleItems";
        }

        [TearDown]
        public void TearDown()
        {
            if (_table != null)
            {
                UnityEngine.Object.DestroyImmediate(_table);
            }

            if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, true);
            }
        }

        [Test]
        public void Fetch_LocalValidFile_ParsesItemsAndUpdatesMetadata()
        {
            var tsvPath = Path.Combine(_tempDir, "items.tsv");
            File.WriteAllText(tsvPath, SAMPLE_TSV);

            _table.DefaultSource.Type = TsvSourceType.Local;
            _table.DefaultSource.LocalSettings.TargetFilePath = tsvPath;

            _table.Fetch();

            Assert.AreEqual(2, _table.Items.Count);
            Assert.AreEqual(101, _table.Items[0].Id);
            Assert.AreEqual("Iron Sword", _table.Items[0].Name);
            Assert.AreEqual(SampleItemRarity.Rare, _table.Items[0].Rarity);
            Assert.IsTrue(_table.AfterFetchedCalled);
            Assert.IsFalse(string.IsNullOrEmpty(_table.LastSyncedTime));
            Assert.AreEqual(DeviceHelper.BuildEnvironment, _table.LastSyncedEnvironment);
        }

        [Test]
        public void Fetch_LocalEmptyPath_LogsErrorAndThrows()
        {
            _table.DefaultSource.Type = TsvSourceType.Local;
            _table.DefaultSource.LocalSettings.TargetFilePath = "";

            LogAssert.Expect(LogType.Error, new Regex("TargetFilePath is empty"));
            Assert.Throws<InvalidOperationException>(() => _table.Fetch());
        }

        [Test]
        public void Fetch_GoogleSheetEmptyOrInvalidUrl_LogsErrorAndThrows()
        {
            _table.DefaultSource.Type = TsvSourceType.GoogleSheet;
            _table.DefaultSource.GoogleSheetSettings.PublishTsvUrl = "";

            LogAssert.Expect(LogType.Error, new Regex("PublishTsvUrl is empty or invalid"));
            Assert.Throws<InvalidOperationException>(() => _table.Fetch());

            _table.DefaultSource.GoogleSheetSettings.PublishTsvUrl = "Assets/Data/not_a_url.tsv";
            LogAssert.Expect(LogType.Error, new Regex("PublishTsvUrl is empty or invalid"));
            Assert.Throws<InvalidOperationException>(() => _table.Fetch());
        }

        [Test]
        public void Fetch_MultiEnvironment_UsesActiveEnvAndFailsFastWhenMissing()
        {
            var tsvPath = Path.Combine(_tempDir, "env_items.tsv");
            File.WriteAllText(tsvPath, SAMPLE_TSV);

            _table.UseEnvironmentConfigs = true;
            _table.DevSource.Type = TsvSourceType.Local;
            _table.StagingSource.Type = TsvSourceType.Local;
            _table.ProdSource.Type = TsvSourceType.Local;

            var activeEnv = DeviceHelper.BuildEnvironment;
            if (activeEnv != BuildEnvironment.Development)
            {
                _table.DevSource.LocalSettings.TargetFilePath = tsvPath;
            }
            if (activeEnv != BuildEnvironment.Staging)
            {
                _table.StagingSource.LocalSettings.TargetFilePath = tsvPath;
            }
            if (activeEnv != BuildEnvironment.Production)
            {
                _table.ProdSource.LocalSettings.TargetFilePath = tsvPath;
            }

            LogAssert.Expect(LogType.Error, new Regex($"\\({activeEnv}\\): TargetFilePath is empty"));
            Assert.Throws<InvalidOperationException>(() => _table.Fetch());

            _table.GetSource(activeEnv).LocalSettings.TargetFilePath = tsvPath;
            _table.Fetch();

            Assert.AreEqual(2, _table.Items.Count);
            Assert.AreEqual(activeEnv, _table.LastSyncedEnvironment);
        }

        [Test]
        public void Fetch_GoogleSheetWithTsvCache_WritesTsvFile()
        {
            using var server = StartSingleResponseServer(SAMPLE_TSV);

            _table.DefaultSource.Type = TsvSourceType.GoogleSheet;
            _table.DefaultSource.GoogleSheetSettings.PublishTsvUrl = server.Url;
            _table.DefaultSource.GoogleSheetSettings.CacheFile = true;
            _table.DefaultSource.GoogleSheetSettings.CachePath = _tempDir;
            _table.DefaultSource.GoogleSheetSettings.IsConvertJson = false;

            _table.Fetch();

            var expectedFile = Path.Combine(_tempDir, $"{_table.name}.tsv");
            Assert.IsTrue(File.Exists(expectedFile));
            Assert.AreEqual(SAMPLE_TSV, File.ReadAllText(expectedFile));
            Assert.AreEqual(2, _table.Items.Count);
        }

        [Test]
        public void Fetch_GoogleSheetWithJsonCache_WritesIndentedJsonFile()
        {
            using var server = StartSingleResponseServer(SAMPLE_TSV);

            _table.DefaultSource.Type = TsvSourceType.GoogleSheet;
            _table.DefaultSource.GoogleSheetSettings.PublishTsvUrl = server.Url;
            _table.DefaultSource.GoogleSheetSettings.CacheFile = true;
            _table.DefaultSource.GoogleSheetSettings.CachePath = _tempDir;
            _table.DefaultSource.GoogleSheetSettings.IsConvertJson = true;

            _table.Fetch();

            var expectedFile = Path.Combine(_tempDir, $"{_table.name}.json");
            Assert.IsTrue(File.Exists(expectedFile));

            var json = File.ReadAllText(expectedFile);
            Assert.IsTrue(json.StartsWith("["));
            Assert.IsTrue(json.Contains("\n"));
            Assert.IsTrue(json.Contains("\"Iron Sword\""));
            Assert.IsTrue(json.Contains("\"Health Potion\""));
            Assert.AreEqual(2, _table.Items.Count);
        }

        [Test]
        public void OpenSource_GoogleSheetEmptyUrl_LogsErrorWithoutFallback()
        {
            _table.DefaultSource.Type = TsvSourceType.GoogleSheet;
            _table.DefaultSource.GoogleSheetSettings.GoogleSheetUrl = "";
            _table.DefaultSource.GoogleSheetSettings.PublishTsvUrl = "https://example.com/publish.tsv";

            LogAssert.Expect(LogType.Error, new Regex("GoogleSheetUrl is empty or invalid"));
            _table.OpenSource();
        }

        private static TestHttpServer StartSingleResponseServer(string body)
        {
            var port = GetFreePort();
            var url = $"http://127.0.0.1:{port}/";
            var listener = new HttpListener();
            listener.Prefixes.Add(url);
            listener.Start();

            Task.Run(() =>
            {
                try
                {
                    var context = listener.GetContext();
                    var bytes = Encoding.UTF8.GetBytes(body);
                    context.Response.ContentType = "text/tab-separated-values; charset=utf-8";
                    context.Response.ContentLength64 = bytes.Length;
                    context.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    context.Response.OutputStream.Close();
                }
                catch (HttpListenerException)
                {
                }
                catch (ObjectDisposedException)
                {
                }
            });

            return new TestHttpServer(listener, url);
        }

        private static int GetFreePort()
        {
            var tcp = new TcpListener(IPAddress.Loopback, 0);
            tcp.Start();
            var port = ((IPEndPoint)tcp.LocalEndpoint).Port;
            tcp.Stop();
            return port;
        }

        private sealed class TestHttpServer : IDisposable
        {
            private readonly HttpListener _listener;

            public string Url { get; }

            public TestHttpServer(HttpListener listener, string url)
            {
                _listener = listener;
                Url = url;
            }

            public void Dispose()
            {
                _listener.Stop();
                _listener.Close();
            }
        }
    }
}
