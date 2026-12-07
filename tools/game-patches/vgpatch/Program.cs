using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
// VGun (Unity 2020.3): its Mono System.Core's NamedPipeServerStream constructor throws NotImplementedException, so the
// VR AI Director link never opened its pipe. Point every use in the link at Capstone.AutoDirector.VRAIDirectorPipe
// (VRAIDirector.LinkPipe.dll), which makes the pipe with the Win32 functions when NamedPipeServerStream isn't implemented.
// args: <Assembly-CSharp.dll> <Managed dir> <VRAIDirector.LinkPipe.dll> <out Assembly-CSharp.dll>
var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(args[1]);
var module = ModuleDefinition.ReadModule(args[0], new ReaderParameters { AssemblyResolver = resolver });
var pipeModule = ModuleDefinition.ReadModule(args[2], new ReaderParameters { AssemblyResolver = resolver });
var pipeDef = pipeModule.GetType("Capstone.AutoDirector.VRAIDirectorPipe");
var pipeType = module.ImportReference(pipeDef);
var pipeCtor = module.ImportReference(pipeDef.Methods.Single(m => m.IsConstructor && m.Parameters.Count == 1));
var pipeWait = module.ImportReference(pipeDef.Methods.Single(m => m.Name == "WaitForConnection"));
var pipeIsConnected = module.ImportReference(pipeDef.Methods.Single(m => m.Name == "get_IsConnected"));
var pipeHandle = module.ImportReference(pipeDef.Methods.Single(m => m.Name == "get_PipeHandle"));
var link = module.GetType("Capstone.AutoDirector.VRAIDirectorLink");
bool IsPipe(TypeReference t) => t.FullName is "System.IO.Pipes.NamedPipeServerStream" or "System.IO.Pipes.PipeStream";
int changes = 0;
IEnumerable<TypeDefinition> All(TypeDefinition t) => new[] { t }.Concat(t.NestedTypes.SelectMany(All));
foreach (var type in All(link))
{
    foreach (var f in type.Fields.Where(f => IsPipe(f.FieldType))) { f.FieldType = pipeType; changes++; }
    foreach (var m in type.Methods)
    {
        foreach (var p in m.Parameters.Where(p => IsPipe(p.ParameterType))) { p.ParameterType = pipeType; changes++; }
        if (!m.HasBody) continue;
        m.Body.SimplifyMacros();
        foreach (var v in m.Body.Variables.Where(v => IsPipe(v.VariableType))) { v.VariableType = pipeType; changes++; }
        var il = m.Body.GetILProcessor();
        foreach (var ins in m.Body.Instructions.ToList())
        {
            if (ins.Operand is FieldReference fr && IsPipe(fr.FieldType) && fr.DeclaringType.Resolve() is { } dt && All(link).Contains(dt))
            { ins.Operand = dt.Fields.Single(f => f.Name == fr.Name); continue; }
            if (ins.Operand is not MethodReference mr || !IsPipe(mr.DeclaringType)) continue;
            switch (mr.Name)
            {
                case ".ctor" when mr.Parameters.Count == 5:
                    // stack: name, direction, instances, mode, options -> drop the four settings (the pipe uses the same ones)
                    for (var i = 0; i < 4; i++) il.InsertBefore(ins, il.Create(OpCodes.Pop));
                    ins.Operand = pipeCtor; changes++; break;
                case "WaitForConnection": ins.OpCode = OpCodes.Callvirt; ins.Operand = pipeWait; changes++; break;
                case "get_IsConnected": ins.OpCode = OpCodes.Callvirt; ins.Operand = pipeIsConnected; changes++; break;
                case "get_SafePipeHandle": ins.OpCode = OpCodes.Callvirt; ins.Operand = pipeHandle; changes++; break;
                default: throw new InvalidOperationException($"Unhandled pipe member {mr.FullName} in {m.FullName}");
            }
        }
        m.Body.OptimizeMacros();
    }
}
// Later VGun builds (2026-12-05) dropped two source fixes; put them back when the code is in its unfixed form.
// 1) BroadcastServer listens on IPAddress.Any: use Loopback when VR AI Director launched the game.
// 2) AIPanel shows itself in the headset on start: keep it hidden when VR AI Director launched the game.
var hub = module.GetType("VGuns.Broadcast.BroadcastHub");
var launched = hub?.Methods.SingleOrDefault(m => m.Name == "get_LaunchedByDirectorApp");
var bserver = module.GetType("VGuns.Broadcast.BroadcastServer");
if (launched != null && bserver != null)
{
    bool IsAny(Instruction i) => i.OpCode == OpCodes.Ldsfld && i.Operand is FieldReference f && f.Name == "Any" && f.DeclaringType.Name == "IPAddress";
    bool UsesLoopback(MethodDefinition m) => m.Body.Instructions.Any(i => i.Operand is FieldReference f && f.Name == "Loopback");
    foreach (var m in bserver.Methods.Where(m => m.HasBody && m.Body.Instructions.Any(IsAny) && !UsesLoopback(m)))
    {
        m.Body.SimplifyMacros();
        var il = m.Body.GetILProcessor();
        var any = m.Body.Instructions.Single(IsAny);
        var anyField = (FieldReference)any.Operand;
        var loopback = new FieldReference("Loopback", anyField.FieldType, anyField.DeclaringType);
        var loadAny = il.Create(OpCodes.Ldsfld, anyField);
        var join = il.Create(OpCodes.Nop);
        any.OpCode = OpCodes.Call; any.Operand = launched;
        var seq = new[] { il.Create(OpCodes.Brfalse, loadAny), il.Create(OpCodes.Ldsfld, loopback), il.Create(OpCodes.Br, join), loadAny, join };
        var a = any; foreach (var ins in seq) { il.InsertAfter(a, ins); a = ins; }
        m.Body.OptimizeMacros(); changes++;
        Console.WriteLine("loopback when launched by app: " + m.FullName);
    }
    var panel = module.GetType("VGuns.Broadcast.AIPanel");
    bool IsShow(Instruction i) => i.OpCode == OpCodes.Ldsfld && i.Operand is FieldReference f && f.Name == "ShowPanelOnStart";
    foreach (var m in panel?.Methods.Where(m => m.HasBody && m.Body.Instructions.Any(IsShow)) ?? Enumerable.Empty<MethodDefinition>())
    {
        var show = m.Body.Instructions.Single(IsShow);
        if (show.Next.Operand is MethodReference nx && nx.Name == "get_LaunchedByDirectorApp") continue;
        m.Body.SimplifyMacros();
        var il = m.Body.GetILProcessor();
        var seq = new[] { il.Create(OpCodes.Call, launched), il.Create(OpCodes.Ldc_I4_0), il.Create(OpCodes.Ceq), il.Create(OpCodes.And) };
        var a = show; foreach (var ins in seq) { il.InsertAfter(a, ins); a = ins; }
        m.Body.OptimizeMacros(); changes++;
        Console.WriteLine("panel hidden when launched by app: " + m.FullName);
    }
}
// Nothing else in the assembly may still use NamedPipeServerStream.
var left = module.Types.SelectMany(All).SelectMany(t => t.Methods).Where(m => m.HasBody)
    .SelectMany(m => m.Body.Instructions.Select(i => (m, i)))
    .Where(x => x.i.Operand is MemberReference r && (r.FullName.Contains("NamedPipeServerStream") )).ToList();
foreach (var (m, i) in left) Console.WriteLine("still uses pipe: " + m.FullName + " :: " + i);
Console.WriteLine($"{changes} changes");
if (left.Count > 0) return 1;
module.Write(args[3]);
Console.WriteLine("written");
return 0;
