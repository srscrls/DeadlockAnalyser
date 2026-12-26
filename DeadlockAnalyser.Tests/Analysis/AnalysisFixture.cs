using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Tests.Analysis;

internal static class AnalysisFixture
{
    internal static CycleStep[] Cycle(string type = "keylock", string? index = "CX", string? request = "wait")
    {
        var reader = new Participant("a", "41", null, null, null,
            [new("dbo.Read", "1", "SELECT Id, Amount FROM dbo.T WITH (REPEATABLEREAD)")])
            { Attributes = new Dictionary<string,string> { ["waitresource"] = "KEY: 5:100 (111111111111)" } };
        var writer = new Participant("b", "42", null, null, null, [])
            { Attributes = new Dictionary<string,string> { ["waitresource"] = "KEY: 5:100 (222222222222)" } };
        var attrs = new Dictionary<string,string> { ["dbid"]="5", ["hobtid"]="100" };
        var a = new Resource(type, "1", "Db.dbo.T", index, [new("b","X",null)], [new("a","S","wait")]) { Attributes=attrs };
        var b = new Resource("keylock","2","Db.dbo.T","IX",[new("a","S",null)], [new("b","X",request)]) { Attributes=attrs };
        return CycleList.Build(new GraphDetails(new(["a"],[reader,writer],[a,b]))).Paths.Single();
    }
}
