"""Exercise the scan against real compiler XML, including builds with CS1591 suppressed."""

from contextlib import redirect_stdout
from io import StringIO
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import xml_doc_coverage as coverage


class XmlDocCoverageTest(unittest.TestCase):
    def test_filters_and_compiler_ids(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            project = root / "src/Fixture"
            project.mkdir(parents=True)
            (project / "Fixture.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFrameworks>net481;net9.0</TargetFrameworks>
              <IsPackable>true</IsPackable><PackageId>Fixture</PackageId><LangVersion>latest</LangVersion>
              <GenerateDocumentationFile>true</GenerateDocumentationFile><NoWarn>1591</NoWarn>
              </PropertyGroup></Project>""", encoding="utf-8")
            (project / "Api.cs").write_text("""namespace Example;
/// <summary>A fixture.</summary>
public class Api {
    public int Value { get; set; }
    /// <summary> </summary>
    public int this[int i] => i;
    public int Field;
    private int PrivateValue => 0;
    /// <inheritdoc/>
    public override string ToString() => "";
    public void Update<T>(ref T value) {}
#if NETFRAMEWORK
    protected int LegacyOnly => 0;
#endif
}
""", encoding="utf-8")

            def scan(*args):
                output = StringIO()
                with patch.object(coverage, "ROOT", root), patch.object(sys, "argv", ["check", "--json", *args]), redirect_stdout(output):
                    status = coverage.main()
                return status, json.loads(output.getvalue())

            status, report = scan()
            self.assertEqual(status, 1)
            self.assertEqual(report["checked"], 11)
            expected = {
                "P:Example.Api.Value": "missing",
                "P:Example.Api.Item(System.Int32)": "empty",
                "M:Example.Api.Update``1(``0@)": "missing",
            }
            for tfm in ("net9.0", "net481"):
                gaps = [item for item in report["missing"] if item["framework"] == tfm]
                self.assertEqual({item["id"]: item["reason"] for item in gaps},
                                 expected if tfm == "net9.0" else {**expected, "P:Example.Api.LegacyOnly": "missing"})
                prop = next(item for item in gaps if item["id"] == "P:Example.Api.Value")
                self.assertEqual((prop["file"], prop["line"]), ("src/Fixture/Api.cs", 4))

            status, report = scan("--framework", "net9.0", "--visibility", "all", "--kind", "Property", "Field")
            self.assertEqual(status, 1)
            self.assertEqual({item["id"] for item in report["missing"]}, {
                "F:Example.Api.Field", "P:Example.Api.PrivateValue", "P:Example.Api.Value", "P:Example.Api.Item(System.Int32)",
            })
            status, report = scan("--framework", "net9.0", "--kind", "Type")
            self.assertEqual((status, report["checked"], report["missing"]), (0, 1, []))


if __name__ == "__main__":
    unittest.main()
