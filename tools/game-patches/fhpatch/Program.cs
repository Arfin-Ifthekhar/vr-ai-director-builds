using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
// First Hand build of 2026-11-27: when VR AI Director launched the game (VRAIDETECTOR_PIPE is set),
//  - NorthStar.StreamServer (Assembly-CSharp) must not start its web server (it lost that check; its scenes set allowLan and a moderator key);
//  - AICameraDirector.DirectorWebServer must listen on IPAddress.Loopback instead of IPAddress.Any.
// args: <Managed dir> <out dir>
var dir = args[0]; var outDir = args[1];
var resolver = new DefaultAssemblyResolver(); resolver.AddSearchDirectory(dir);
(MethodReference getEnv, MethodReference isNullOrEmpty) EnvRefs(ModuleDefinition m)
{
    var calls = m.Types.SelectMany(t => new[] { t }.Concat(t.NestedTypes)).SelectMany(t => t.Methods).Where(x => x.HasBody)
        .SelectMany(x => x.Body.Instructions).Where(i => i.OpCode == OpCodes.Call).Select(i => i.Operand).OfType<MethodReference>().ToList();
    return (calls.First(c => c.DeclaringType.FullName == "System.Environment" && c.Name == "GetEnvironmentVariable" && c.Parameters.Count == 1),
            calls.First(c => c.DeclaringType.FullName == "System.String" && c.Name == "IsNullOrEmpty"));
}
// 1. StreamServer.Start: return at once when launched by the app.
var cs = ModuleDefinition.ReadModule(Path.Combine(dir, "Assembly-CSharp.dll"), new ReaderParameters { AssemblyResolver = resolver });
var (getEnv, isNull) = EnvRefs(cs);
var start = cs.GetType("NorthStar.StreamServer").Methods.Single(m => m.Name == "Start" && !m.HasParameters);
start.Body.SimplifyMacros();
var il = start.Body.GetILProcessor();
var first = start.Body.Instructions[0];
foreach (var ins in new[] { il.Create(OpCodes.Ldstr, "VRAIDETECTOR_PIPE"), il.Create(OpCodes.Call, getEnv), il.Create(OpCodes.Call, isNull),
             il.Create(OpCodes.Brtrue, first), il.Create(OpCodes.Ret) })
    il.InsertBefore(first, ins);
start.Body.OptimizeMacros();
cs.Write(Path.Combine(outDir, "Assembly-CSharp.dll"));
Console.WriteLine("patched " + start.FullName);
// 2. DirectorWebServer: Loopback instead of Any when launched by the app.
var ai = ModuleDefinition.ReadModule(Path.Combine(dir, "AICameraDirector.dll"), new ReaderParameters { AssemblyResolver = resolver });
var (getEnv2, isNull2) = EnvRefs(ai);
bool IsAny(Instruction i) => i.OpCode == OpCodes.Ldsfld && ((FieldReference)i.Operand).Name == "Any" && ((FieldReference)i.Operand).DeclaringType.Name == "IPAddress";
var method = ai.GetType("AICameraDirector.DirectorWebServer").Methods.Single(m => m.HasBody && m.Body.Instructions.Any(IsAny));
method.Body.SimplifyMacros();
var il2 = method.Body.GetILProcessor();
var any = method.Body.Instructions.Single(IsAny);
var anyField = (FieldReference)any.Operand;
var loopback = new FieldReference("Loopback", anyField.FieldType, anyField.DeclaringType);
var loadAny = il2.Create(OpCodes.Ldsfld, anyField);
var join = il2.Create(OpCodes.Nop);
any.OpCode = OpCodes.Ldstr; any.Operand = "VRAIDETECTOR_PIPE";
var a = any;
foreach (var ins in new[] { il2.Create(OpCodes.Call, getEnv2), il2.Create(OpCodes.Call, isNull2), il2.Create(OpCodes.Brtrue, loadAny),
             il2.Create(OpCodes.Ldsfld, loopback), il2.Create(OpCodes.Br, join), loadAny, join })
{ il2.InsertAfter(a, ins); a = ins; }
method.Body.OptimizeMacros();
ai.Write(Path.Combine(outDir, "AICameraDirector.dll"));
Console.WriteLine("patched " + method.FullName);
