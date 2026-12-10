// Regression tests for the OVL archive parser, run against the embedded fixture archives.
//
// Copyright © 2026 OpenRCT3 Contributors. All rights reserved.

using NUnit.Framework;
using OpenCobra.OVL;
using OpenCobra.OVL.Files;
using System.Reflection;
using System.IO;
using System.Text;

namespace OpenCobra.Tests.OVL;

[TestFixture]
public class OvlTests {
  // Every embedded "*.common.ovl" fixture under Fixtures/OVL/ gets its own test case here
  // automatically. The paired ".unique.ovl" is resolved the same way Ovl.Load does, so both
  // files must land in the same temp directory under matching names.
  private static IEnumerable<string> CommonOvlResourceNames() =>
    Assembly.GetExecutingAssembly().GetManifestResourceNames().Where(n => n.EndsWith(".common.ovl"));

  [TestCaseSource(nameof(CommonOvlResourceNames))]
  public void Load_FromFixtureOvl_ExtractsSaneEntries(string commonResourceName) {
    var tempDir = Directory.CreateTempSubdirectory().FullName;
    try {
      using var ovl = LoadFixture(commonResourceName, tempDir);

      Assert.That(ovl.Count, Is.GreaterThan(0));
      Assert.That(ovl.Keys.Where(k => string.IsNullOrWhiteSpace(k.Name)), Is.Empty);
      // Symbol names are written as "Name:Tag" on disk; the parser strips the tag suffix.
      Assert.That(ovl.Keys.Where(k => k.Name.Contains(':')), Is.Empty);
      Assert.That(ovl.Keys.Where(k => k.Type == FileType.Unknown), Is.Empty);
      Assert.That(ovl.Keys.Select(k => (k.Name, k.Type)), Is.Unique);
    } finally {
      Directory.Delete(tempDir, recursive: true);
    }
  }

  [TestCaseSource(nameof(CommonOvlResourceNames))]
  public void ReadResource_FromFixtureOvl_ReturnsEntrySizedData(string commonResourceName) {
    var tempDir = Directory.CreateTempSubdirectory().FullName;
    try {
      using var ovl = LoadFixture(commonResourceName, tempDir);

      foreach (var (file, entry) in ovl) {
        Assert.That(ovl.TryGetDataPointer(file, out _), Is.True, file.ToString());
        var data = ovl.ReadResource(file);
        Assert.That(data, Is.Not.Null, file.ToString());
        Assert.That(data!.Length, Is.EqualTo(entry.Size), file.ToString());
      }
    } finally {
      Directory.Delete(tempDir, recursive: true);
    }
  }

  [TestCaseSource(nameof(CommonOvlResourceNames))]
  public void ReadResource_FromFixtureOvl_SvdDataIsNotItsOwnNameFragment(string commonResourceName) {
    // Guards .agents/bugs/ovl-resource-relocation.md: a misaligned symbol stride used to return a
    // fragment of each resource's own name as its data.
    var tempDir = Directory.CreateTempSubdirectory().FullName;
    try {
      using var ovl = LoadFixture(commonResourceName, tempDir);

      foreach (var (file, _) in ovl.Where(kv => kv.Key.Type == FileType.SceneryItemVisual)) {
        var data = ovl.ReadResource(file);
        Assert.That(data, Is.Not.Null, file.ToString());

        var head = Encoding.ASCII.GetString(data!, 0, Math.Min(4, data!.Length));
        if (head.Length == 0 || head.Any(c => c < ' ' || c > '~')) continue;
        Assert.That(file.Name.Contains(head, StringComparison.OrdinalIgnoreCase), Is.False,
          $"{file}: data starts with a fragment of its own name ('{head}')");
      }
    } finally {
      Directory.Delete(tempDir, recursive: true);
    }
  }

  [TestCaseSource(nameof(CommonOvlResourceNames))]
  public void Find_FromFixtureOvl_MatchesKnownEntries(string commonResourceName) {
    var tempDir = Directory.CreateTempSubdirectory().FullName;
    try {
      using var ovl = LoadFixture(commonResourceName, tempDir);

      foreach (var file in ovl.Keys) {
        var byNameAndType = ovl.Find(file.Name, file.Type);
        Assert.That(byNameAndType, Is.Not.Null, file.ToString());
        Assert.That(byNameAndType!.Type, Is.EqualTo(file.Type));

        var byType = ovl.Find(null, file.Type);
        Assert.That(byType, Is.Not.Null);
        Assert.That(byType!.Type, Is.EqualTo(file.Type));
      }
    } finally {
      Directory.Delete(tempDir, recursive: true);
    }
  }

  [Test]
  public void TryResolveRelocation_ForNullPointer_ReturnsFalse() {
    var commonResourceName = CommonOvlResourceNames().First();
    var tempDir = Directory.CreateTempSubdirectory().FullName;
    try {
      using var ovl = LoadFixture(commonResourceName, tempDir);

      // A null pointer must never resolve to whatever block happens to start at offset 0.
      Assert.That(ovl.TryResolveRelocation(0, out _, out _), Is.False);
      Assert.That(ovl.TryResolveString(0, out _), Is.False);
    } finally {
      Directory.Delete(tempDir, recursive: true);
    }
  }

  private static Ovl LoadFixture(string commonResourceName, string tempDir) {
    var assembly = Assembly.GetExecutingAssembly();
    var uniqueResourceName = commonResourceName[..^".common.ovl".Length] + ".unique.ovl";

    var commonPath = Path.Combine(tempDir, "fixture.common.ovl");
    CopyResourceTo(assembly, commonResourceName, commonPath);

    if (assembly.GetManifestResourceNames().Contains(uniqueResourceName))
      CopyResourceTo(assembly, uniqueResourceName, Path.Combine(tempDir, "fixture.unique.ovl"));

    return Ovl.Load(commonPath);
  }

  private static void CopyResourceTo(Assembly assembly, string resourceName, string destPath) {
    using var stream = assembly.GetManifestResourceStream(resourceName);
    Assert.That(stream, Is.Not.Null, $"Embedded resource '{resourceName}' not found.");
    using var fs = File.OpenWrite(destPath);
    stream.CopyTo(fs);
  }
}
