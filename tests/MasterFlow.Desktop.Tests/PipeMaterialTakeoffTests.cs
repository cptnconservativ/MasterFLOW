using MasterFlow.Application.Tools;
using MasterFlow.Desktop.ViewModels;
using MasterFlow.Domain;
using MasterFlow.Persistence;

namespace MasterFlow.Desktop.Tests;

/// <summary>Review defect 7: an explicit pipe material survives LandXML import, editing and save/reopen, and prices the takeoff.</summary>
public class PipeMaterialTakeoffTests
{
    private const string Xml = """
        <?xml version="1.0" encoding="UTF-8"?>
        <LandXML xmlns="http://www.landxml.org/schema/LandXML-1.2" version="1.2">
          <Units><Imperial linearUnit="USSurveyFoot" areaUnit="squareFoot" volumeUnit="cubicFeet"/></Units>
          <PipeNetworks>
            <PipeNetwork name="PVC run" pipeNetType="storm">
              <Structs>
                <Struct name="CB-1" elevRim="105.20" elevSump="100.00" desc="Curb inlet"><Center>5000 2000</Center><InletStruct/><Invert elev="100.50" flowDir="out" refPipe="P-1"/></Struct>
                <Struct name="OUT-1" elevRim="104.00" elevSump="98.00"><Center>5100 2000</Center><OutletStruct/><Invert elev="99.50" flowDir="in" refPipe="P-1"/></Struct>
              </Structs>
              <Pipes>
                <Pipe name="P-1" refStart="CB-1" refEnd="OUT-1" length="100.0"><CircPipe diameter="1.5" material="PVC"/></Pipe>
              </Pipes>
            </PipeNetwork>
          </PipeNetworks>
        </LandXML>
        """;

    private static IReadOnlyList<object?> PipeLine(ToolResult r) => r.Tables[0].Rows.Single(x => ((string)x[0]!).StartsWith("Pipe "));

    private static ToolResult Takeoff(StormNetwork net)
    {
        var tool = new QuantityTool();
        var ctx = new DesignToolContext(UnitSystem.USCustomary, net);
        var r = tool.Run(tool.SampleInput(ctx), ctx);
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        return r;
    }

    [Fact]
    public void ImportedPvc_IsPricedAsPvc_ThroughEditAndSaveReopen()
    {
        string dir = Path.Combine(Path.GetTempPath(), "mf-mat-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var vm = MainViewModel.CreateWithSample();
            vm.ImportLandXmlBytes(System.Text.Encoding.UTF8.GetBytes(Xml), "pvc.xml");
            var n = vm.SelectedNetwork!;
            var pipe = n.ToModel().Pipes.Single();
            Assert.Equal("PVC", pipe.Material);
            Assert.Equal(0.013, pipe.ManningN);                       // n is unchanged by the material
            Assert.Contains("\tPVC", n.PipesText);                    // shown in the editable table

            // an edit elsewhere in the row keeps the material
            Assert.Contains("\t100.5\t", n.PipesText);
            n.PipesText = n.PipesText.Replace("\t100.5\t", "\t100.6\t");
            n.Name = "PVC run (edited)";
            string path = Path.Combine(dir, "p.mfproj");
            vm.SaveTo(path);
            var reopened = new MainViewModel();
            reopened.LoadFrom(path);
            var net = reopened.Networks.Single().ToModel();
            Assert.Equal("PVC", net.Pipes.Single().Material);

            var line = PipeLine(Takeoff(net));
            Assert.Equal("Pipe 18 in PVC", line[0]);
            Assert.Equal("LF", line[1]);
            Assert.Equal(100.0, (double)line[2]!, 6);
            Assert.Equal(65.0, (double)line[3]!, 6);
            Assert.Equal(6500.0, (double)line[4]!, 6);                // not $8,000 for RCP
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void UnknownMaterial_FallsBackOnN_AndSaysSo()
    {
        var net = new StormNetwork
        {
            Pipes = [new NetworkPipe { Name = "P-1", From = "CB-1", To = "OUT-1", Rise = 1.5, Span = 1.5, Length = 100, UpstreamInvert = 100.5, DownstreamInvert = 99.5, ManningN = 0.013, Discharge = 5 }],
            Structures = [new NetworkStructure { Name = "CB-1", Kind = "inlet", RimElevation = 105.2 }, new NetworkStructure { Name = "OUT-1", Kind = "outlet", RimElevation = 104 }],
        };
        var r = Takeoff(net);
        var line = PipeLine(r);
        Assert.Equal("Pipe 18 in RCP", line[0]);
        Assert.Equal(8000.0, (double)line[4]!, 6);
        Assert.Contains(r.Messages, m => m.Code == "I-QT-003" && m.Text.Contains("P-1 (RCP, n 0.013)"));
        // explicit material beats the roughness: n 0.013 but marked PVC
        var pvc = Takeoff(net with { Pipes = [net.Pipes[0] with { Material = "PVC" }] });
        Assert.Equal("Pipe 18 in PVC", PipeLine(pvc)[0]);
        Assert.DoesNotContain(pvc.Messages, m => m.Code == "I-QT-003");
    }

    [Fact]
    public void OlderProjectWithoutMaterial_StillReads()
    {
        string json = ProjectFile.Serialize(new Project { Networks = [new StormNetwork { Pipes = [new NetworkPipe { Name = "P", From = "A", To = "B", Rise = 1.5, Span = 1.5, Length = 10, ManningN = 0.010 }] }] });
        var node = System.Text.Json.Nodes.JsonNode.Parse(json)!;
        node["project"]!["networks"]![0]!["pipes"]![0]!.AsObject().Remove("material");
        var back = ProjectFile.Deserialize(node.ToJsonString());
        Assert.Equal("", back.Networks[0].Pipes[0].Material);
        Assert.Equal("RCP", PipeMaterials.Normalize("Reinforced concrete"));
        Assert.Equal("HDPE", PipeMaterials.Normalize("Corrugated HDPE"));
    }
}
