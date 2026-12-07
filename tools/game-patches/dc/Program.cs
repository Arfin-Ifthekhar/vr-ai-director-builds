using ICSharpCode.Decompiler; using ICSharpCode.Decompiler.CSharp; using ICSharpCode.Decompiler.Metadata; using ICSharpCode.Decompiler.TypeSystem;
var file = args[0];
var res = new UniversalAssemblyResolver(file, false, null); res.AddSearchDirectory(Path.GetDirectoryName(file));
var d = new CSharpDecompiler(file, res, new DecompilerSettings{ThrowOnAssemblyResolveErrors=false});
if (args.Length == 1) { foreach (var t in d.TypeSystem.MainModule.TypeDefinitions) Console.WriteLine(t.FullName); return; }
foreach (var name in args.Skip(1)) { var t = d.TypeSystem.MainModule.TypeDefinitions.First(x => x.FullName == name || x.Name == name); Console.WriteLine(d.DecompileTypeAsString(t.FullTypeName)); }
