using System.Text;
using System.Text.Json;
using Jint;
using QueenBee.Contracts;

// One engine per process. No CLR objects, module resolver, filesystem or network bindings.
try
{
    var engine = new Engine(o => o.Strict().DisableStringCompilation().LimitRecursion(64)
        .LimitMemory(16 * 1024 * 1024).MaxStatements(250000).TimeoutInterval(TimeSpan.FromMilliseconds(500)));
    var source = JsonSerializer.Deserialize<string>(Console.ReadLine()!)!;
    engine.Execute(source);
    engine.Execute("""
        function __queenStep(input) {
          const p=JSON.parse(input);
          return JSON.stringify(step(p.event,p.state,Object.freeze(p.parameters)));
        }
        """);
    Console.WriteLine("READY");
    while (Console.ReadLine() is { } line)
    {
        var json = engine.Invoke("__queenStep", line).AsString();
        var result = JsonSerializer.Deserialize<Step>(json, Wire.Json)!;
        if (result.Effects.Length > 8 || Encoding.UTF8.GetByteCount(result.State?.ToJsonString() ?? "") > 65536 ||
           Encoding.UTF8.GetByteCount(json) > 131072) throw new InvalidDataException();
        Console.WriteLine(JsonSerializer.Serialize(result, Wire.Json));
    }
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.GetType().Name);
    return 5;
}
