using Forge.DebugFixture;

Console.WriteLine("forge-debug-fixture: begin");
var result = ProbeComponent.Compute(2, 3);
var after = result + 1;
Console.WriteLine($"forge-debug-fixture: result={result} after={after}");
