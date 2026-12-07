using System.Reflection;
using System.Reflection.Emit;
using VRAIDirector.GameBuilder;
using Xunit;

namespace VRAIDirector.GameBuilder.Tests;

/// <summary>Unity 2020.3 and older ship a System.Core whose NamedPipeServerStream constructor only throws
/// NotImplementedException; the Game Builder refuses such builds unless they carry the VRAIDirectorPipe fallback.</summary>
public sealed class StubbedPipeTests : IDisposable
{
    private readonly string _managed = Path.Combine(Path.GetTempPath(), "vraid-stubpipe-" + Guid.NewGuid().ToString("N"));
    public StubbedPipeTests() => Directory.CreateDirectory(_managed);
    public void Dispose() { try { Directory.Delete(_managed, true); } catch (IOException) { } }

    /// <summary>Writes a System.Core.dll with a System.IO.Pipes.NamedPipeServerStream whose seven-parameter constructor
    /// either throws NotImplementedException (as in Unity 2020.3) or returns normally (as in Unity 6).</summary>
    private void WriteSystemCore(bool stubbed)
    {
        var assembly = new PersistedAssemblyBuilder(new AssemblyName("System.Core"), typeof(object).Assembly);
        var module = assembly.DefineDynamicModule("System.Core");
        var type = module.DefineType("System.IO.Pipes.NamedPipeServerStream", TypeAttributes.Public | TypeAttributes.Sealed);
        var parameters = new[] { typeof(string), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int) };
        var il = type.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, parameters).GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes)!);
        if (stubbed)
        {
            il.Emit(OpCodes.Newobj, typeof(NotImplementedException).GetConstructor(Type.EmptyTypes)!);
            il.Emit(OpCodes.Throw);
        }
        else il.Emit(OpCodes.Ret);
        type.CreateType();
        assembly.Save(Path.Combine(_managed, "System.Core.dll"));
    }

    [Fact]
    public void Finds_the_Unity_2020_pipe_stub()
    {
        WriteSystemCore(stubbed: true);
        Assert.True(LocalPackager.HasStubbedPipeServer(_managed));
    }

    [Fact]
    public void Accepts_a_working_pipe_library()
    {
        WriteSystemCore(stubbed: false);
        Assert.False(LocalPackager.HasStubbedPipeServer(_managed));
    }

    [Fact]
    public void A_build_without_System_Core_is_not_flagged() => Assert.False(LocalPackager.HasStubbedPipeServer(_managed));

    [Fact]
    public void Sees_the_pipe_fallback_only_when_a_script_assembly_carries_it()
    {
        File.WriteAllText(Path.Combine(_managed, "Assembly-CSharp.dll"), "VRAIDirectorLink");
        Assert.False(LocalPackager.HasPipeFallback(_managed));
        File.WriteAllText(Path.Combine(_managed, "VRAIDirector.LinkPipe.dll"), "...VRAIDirectorPipe...");
        Assert.True(LocalPackager.HasPipeFallback(_managed));
    }
}
