using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NFramework.Core.Tests
{
    public class TsvIntegrationTests
    {
        private string _tempTsvFile;

        [SetUp]
        public void SetUp()
        {
            _tempTsvFile = Path.Combine(Application.temporaryCachePath, "test_items.tsv");

            var tsvContent =
                "# Sample Items TSV\n" +
                "Item ID\tItem Name\tprice\tIsAvailable\tRarity\tAttributes\n" +
                "# First row\n" +
                "1\tExcalibur\t1000.5\ttrue\tLegendary\tHoly,Slashing\n" +
                "2\tHealing Potion\t25.0\t1\tCommon\tRestoresHP;Drinkable\n";

            File.WriteAllText(_tempTsvFile, tsvContent);
        }

        [TearDown]
        public void TearDown()
        {
            if (File.Exists(_tempTsvFile))
            {
                File.Delete(_tempTsvFile);
            }
        }

        [Test]
        public void Fetch_LocalFile_PopulatesItemsAndUpdatesMetadata()
        {
            var so = ScriptableObject.CreateInstance<SampleItemTableSO>();
            so.DefaultSource.LocalSettings.TargetFilePath = _tempTsvFile;
            so.Category = "Equipment";

            so.Fetch();

            Assert.AreEqual(2, so.Items.Count);

            var item1 = so.Items[0];
            Assert.AreEqual(1, item1.Id);
            Assert.AreEqual("Excalibur", item1.Name);
            Assert.AreEqual(1000.5f, item1.Price, 0.001f);
            Assert.IsTrue(item1.IsAvailable);
            Assert.AreEqual(SampleItemRarity.Legendary, item1.Rarity);
            CollectionAssert.AreEqual(new[] { "Holy", "Slashing" }, item1.Attributes);

            var item2 = so.Items[1];
            Assert.AreEqual(2, item2.Id);
            Assert.AreEqual("Healing Potion", item2.Name);
            Assert.AreEqual(25.0f, item2.Price, 0.001f);
            Assert.IsTrue(item2.IsAvailable);
            Assert.AreEqual(SampleItemRarity.Common, item2.Rarity);
            CollectionAssert.AreEqual(new[] { "RestoresHP", "Drinkable" }, item2.Attributes);

            Assert.IsTrue(so.AfterFetchedCalled);
            Assert.IsFalse(string.IsNullOrEmpty(so.LastSyncedTime));

            Object.DestroyImmediate(so);
        }

        [Test]
        public async System.Threading.Tasks.Task FetchAsync_LocalFile_PopulatesItemsAndUpdatesMetadata()
        {
            var so = ScriptableObject.CreateInstance<SampleItemTableSO>();
            so.DefaultSource.LocalSettings.TargetFilePath = _tempTsvFile;
            so.Category = "Equipment";

            await so.FetchAsync();

            Assert.AreEqual(2, so.Items.Count);
            Assert.AreEqual("Excalibur", so.Items[0].Name);
            Assert.IsTrue(so.AfterFetchedCalled);
            Assert.IsFalse(string.IsNullOrEmpty(so.LastSyncedTime));

            Object.DestroyImmediate(so);
        }

        [Test]
        public void Fetch_InvalidLocalFile_LogsErrorAndThrowsFileNotFound()
        {
            var so = ScriptableObject.CreateInstance<SampleItemTableSO>();
            so.DefaultSource.LocalSettings.TargetFilePath = Path.Combine(Application.temporaryCachePath, "non_existent_file.tsv");

            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(".*File not found.*"));
            Assert.Throws<FileNotFoundException>(() => so.Fetch());

            Object.DestroyImmediate(so);
        }

        [Test]
        public void Fetch_TracksDiffAndSupportsRevert()
        {
            var so = ScriptableObject.CreateInstance<SampleItemTableSO>();
            so.DefaultSource.LocalSettings.TargetFilePath = _tempTsvFile;

            // 1. Initial fetch: 2 rows added
            so.Fetch();
            Assert.IsNotNull(so.LastDiff);
            Assert.IsTrue(so.LastDiff.HasChanges);
            Assert.AreEqual(2, so.LastDiff.AddedCount);
            Assert.AreEqual(0, so.LastDiff.ModifiedCount);
            Assert.AreEqual(0, so.LastDiff.RemovedCount);
            Assert.AreEqual("+2", so.LastDiff.GetSummaryText());
            Assert.IsTrue(so.CanRevert);

            var firstSyncedTime = so.LastSyncedTime;

            // 2. Re-fetch identical content: no changes
            so.Fetch();
            Assert.IsFalse(so.LastDiff.HasChanges);
            Assert.AreEqual(2, so.LastDiff.UnchangedCount);
            Assert.AreEqual("No changes", so.LastDiff.GetSummaryText());

            // 3. Modify row 0, keep row 1, add row 2
            var updatedTsv =
                "Item ID\tItem Name\tprice\tIsAvailable\tRarity\tAttributes\n" +
                "1\tExcalibur\t1500.5\ttrue\tLegendary\tHoly,Fire\n" +
                "2\tHealing Potion\t25.0\t1\tCommon\tRestoresHP;Drinkable\n" +
                "3\tMana Potion\t30.0\ttrue\tRare\tRestoresMP\n";
            File.WriteAllText(_tempTsvFile, updatedTsv);

            so.Fetch();
            Assert.AreEqual(1, so.LastDiff.AddedCount);
            Assert.AreEqual(1, so.LastDiff.ModifiedCount);
            Assert.AreEqual(0, so.LastDiff.RemovedCount);
            Assert.AreEqual(1, so.LastDiff.UnchangedCount);
            Assert.AreEqual("+1 ~1", so.LastDiff.GetSummaryText());

            var modifiedRow = so.LastDiff.Rows[0];
            Assert.AreEqual(TsvRowDiffType.Modified, modifiedRow.ChangeType);
            Assert.AreEqual(0, modifiedRow.RowIndex);
            Assert.AreEqual(2, modifiedRow.Fields.Count);

            // 4. Revert restores previous 2 items and clears diff
            so.RevertLastFetch();
            Assert.AreEqual(2, so.Items.Count);
            Assert.AreEqual(1000.5f, so.Items[0].Price, 0.001f);
            Assert.AreEqual(firstSyncedTime, so.LastSyncedTime);
            Assert.IsNull(so.LastDiff);
            Assert.IsFalse(so.CanRevert);

            Object.DestroyImmediate(so);
        }
    }
}
