using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
// North Star (AICameraDirector.dll): DirectorWebServer listens on IPAddress.Any.
// When VR AI Director launched the game (VRAIDETECTOR_PIPE is set), listen on IPAddress.Loopback instead.
var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(args[1]);
var module = ModuleDefinition.ReadModule(args[0], new ReaderParameters { AssemblyResolver = resolver });
var server = module.GetType("AICameraDirector.DirectorWebServer");
bool IsAny(Instruction i) => i.OpCode == OpCodes.Ldsfld && ((FieldReference)i.Operand).Name == "Any" && ((FieldReference)i.Operand).DeclaringType.Name == "IPAddress";
var method = server.Methods.Single(m => m.HasBody && m.Body.Instructions.Any(IsAny));
Console.WriteLine("patching " + method.FullName);
method.Body.SimplifyMacros();
var il = method.Body.GetILProcessor();
var any = method.Body.Instructions.Single(IsAny);
var anyField = (FieldReference)any.Operand;
var loopback = new FieldReference("Loopback", anyField.FieldType, anyField.DeclaringType);
var netstandard = module.AssemblyReferences.Single(r => r.Name == "netstandard");
var environment = new TypeReference("System", "Environment", module, netstandard);
var getEnv = new MethodReference("GetEnvironmentVariable", module.TypeSystem.String, environment);
getEnv.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
var stringType = new TypeReference("System", "String", module, netstandard);
var isNullOrEmpty = new MethodReference("IsNullOrEmpty", module.TypeSystem.Boolean, stringType);
isNullOrEmpty.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
var loadAny = il.Create(OpCodes.Ldsfld, anyField);
var join = il.Create(OpCodes.Nop);
any.OpCode = OpCodes.Ldstr; any.Operand = "VRAIDETECTOR_PIPE";
var seq = new[] { il.Create(OpCodes.Call, getEnv), il.Create(OpCodes.Call, isNullOrEmpty), il.Create(OpCodes.Brtrue, loadAny),
    il.Create(OpCodes.Ldsfld, loopback), il.Create(OpCodes.Br, join), loadAny, join };
var a = any;
foreach (var ins in seq) { il.InsertAfter(a, ins); a = ins; }
method.Body.OptimizeMacros();
module.Write(args[2]);
Console.WriteLine("written");
