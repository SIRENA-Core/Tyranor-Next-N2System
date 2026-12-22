using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NitroSharp.NsScript.Compiler;
using NitroSharp.NsScript.VM;
using Xunit;

namespace NitroSharp.NsScript.Tests;

public sealed class EntityActionParsingTests
{
    [Fact]
    public void TakeEntityActionAcceptsConstantsStringsAndUnknownFallback()
    {
        using var temp = new TempDirectory();
        File.WriteAllText(Path.Combine(temp.Path, "actions.nss"), """
            chapter main
            {
                Request("a", OverlayRender);
                Request("a", NormalRender);
                Request("a", ScreenRender);
                Request("a", Smooting);
                Request("a", "Play");
                Request("a", "UnLock");
                Request("a", "Erase");
                Request("a", Enable);
                Request("a", Disable);
                Request("a", Clickable);
                Request("a", UnClickable);
                Request("a", Passive);
                Request("a", Prev);
                Request("a", Increment);
                Request("a", Decrement);
                Request("a", "unknownAction");
            }
            """, Encoding.UTF8);

        string outDir = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outDir);
        var compilation = new Compilation(temp.Path, Encoding.UTF8);
        SourceModuleSymbol module = compilation.GetSourceModule("actions.nss");
        EmittedCompilation emitted = compilation.Emit([module], outDir, "_globals");
        Assert.Empty(emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        using var globals = File.OpenRead(Path.Combine(outDir, "_globals"));
        var locator = new FileSystemNsxModuleLocator(outDir, temp.Path, Encoding.UTF8);
        var vm = new NsScriptVM(locator, globals);
        var builtins = new RecordingBuiltins();
        NsScriptThreadState state = vm.CreateThread("actions", "main")!.Value;
        for (int i = 0; i < 1000; i++)
        {
            if (vm.Tick(ref state, builtins) == NsScriptVM.TickResult.Yield) { break; }
        }

        Assert.Equal(
            [
                NsEntityAction.SetOverlayBlend,
                NsEntityAction.SetNormalBlend,
                NsEntityAction.SetScreenBlend,
                NsEntityAction.EnableFiltering,
                NsEntityAction.Play,
                NsEntityAction.Unlock,
                NsEntityAction.Disable,
                NsEntityAction.Enable,
                NsEntityAction.Disable,
                NsEntityAction.Clickable,
                NsEntityAction.UnClickable,
                NsEntityAction.Passive,
                NsEntityAction.ScrollPrev,
                NsEntityAction.ScrollIncrement,
                NsEntityAction.ScrollDecrement,
                NsEntityAction.Other
            ],
            builtins.Actions);
    }

    [Fact]
    public void BareNextStaysStringInArraysButWorksAsRequestAction()
    {
        using var temp = new TempDirectory();
        File.WriteAllText(Path.Combine(temp.Path, "next.nss"), """
            chapter main
            {
                Array(#a, "0", "Next", "Exit");
                AssocArray(#a, "0", "Next", "Exit");
                Array(#a[Next], 10, "Next");
                assert_eq(#a[Next][0], 10);
                assert_eq(#a[Next][1], "Next");
                Request("a", Next);
                Request("a", "Next");
            }
            """, Encoding.UTF8);

        string outDir = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(outDir);
        var compilation = new Compilation(temp.Path, Encoding.UTF8);
        SourceModuleSymbol module = compilation.GetSourceModule("next.nss");
        EmittedCompilation emitted = compilation.Emit([module], outDir, "_globals");
        Assert.Empty(emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        using var globals = File.OpenRead(Path.Combine(outDir, "_globals"));
        var locator = new FileSystemNsxModuleLocator(outDir, temp.Path, Encoding.UTF8);
        var vm = new NsScriptVM(locator, globals);
        var builtins = new RecordingBuiltins();
        NsScriptThreadState state = vm.CreateThread("next", "main")!.Value;
        for (int i = 0; i < 1000; i++)
        {
            if (vm.Tick(ref state, builtins) == NsScriptVM.TickResult.Yield) { break; }
        }

        Assert.Equal(
            [NsEntityAction.ScrollNext, NsEntityAction.ScrollNext],
            builtins.Actions);
    }

    private sealed class RecordingBuiltins : BuiltInFunctions
    {
        public List<NsEntityAction> Actions { get; } = [];

        public override void Request(in EntityQuery query, NsEntityAction action)
        {
            Assert.Equal("a", query.ToString());
            Actions.Add(action);
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "n2action-tests-" + Guid.NewGuid().ToString("N"));

        public TempDirectory() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch { }
        }
    }
}
