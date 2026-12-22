using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using NitroSharp.NsScript.VM;
using NitroSharp.Text;

namespace NitroSharp.Ui;

internal enum DialogueStepKind
{
    Text,
    Voice,
    Code,
    /// <summary>&lt;k&gt;: wait for a key, then keep appending to the page.</summary>
    Halt,
    /// <summary>Blank line: wait for a key, then start a new page.</summary>
    PageBreak
}

internal readonly record struct DialogueStep(DialogueStepKind Kind)
{
    public ImmutableArray<TextRun> Runs { get; init; }
    public VoiceSegment? Voice { get; init; }
    public CompiledDialogueBlockPart.CodeBlock? Code { get; init; }
}

internal static class DialogueScript
{
    public static List<DialogueStep> Build(in DialogueBlockRef block, FontSettings font)
    {
        var steps = new List<DialogueStep>();
        bool pageHasText = false;
        foreach (CompiledDialogueBlockPart part in block.Block.Parts)
        {
            switch (part)
            {
                case CompiledDialogueBlockPart.Markup markup:
                    AddMarkup(steps, markup.GetText(block.Module), font, ref pageHasText);
                    break;
                case CompiledDialogueBlockPart.CodeBlock code:
                    steps.Add(new DialogueStep(DialogueStepKind.Code) { Code = code });
                    break;
                case CompiledDialogueBlockPart.BlankLine:
                    steps.Add(new DialogueStep(DialogueStepKind.PageBreak));
                    pageHasText = false;
                    break;
            }
        }
        return steps;
    }

    internal static void AddMarkup(List<DialogueStep> steps, string markup, FontSettings font, ref bool pageHasText)
    {
        string text = markup.Replace("\r", "").Trim('\n');
        // Unknown tags are dropped beforehand: they must not stop the story.
        Dialogue dialogue = Dialogue.Parse(DropUnknownTags(text), font);

        bool firstOfPart = true;
        foreach (DialogueSegment segment in dialogue.Segments)
        {
            switch (segment)
            {
                case TextSegment textSegment:
                    ImmutableArray<TextRun> runs = textSegment.TextRuns;
                    // Text split by a code block still starts on its own line.
                    if (firstOfPart && pageHasText && runs.Length > 0)
                    {
                        TextRun first = runs[0];
                        runs = runs.SetItem(0, first.WithText(("\n" + first.Text.ToString().TrimStart('\n')).AsMemory()));
                    }
                    firstOfPart = false;
                    pageHasText = true;
                    steps.Add(new DialogueStep(DialogueStepKind.Text) { Runs = runs });
                    break;
                case VoiceSegment voice:
                    steps.Add(new DialogueStep(DialogueStepKind.Voice) { Voice = voice });
                    break;
                case MarkerSegment { MarkerKind: MarkerKind.Halt }:
                    steps.Add(new DialogueStep(DialogueStepKind.Halt));
                    break;
            }
        }
    }

    private static readonly HashSet<string> s_knownTags = new(StringComparer.OrdinalIgnoreCase)
        { "FONT", "SPAN", "RUBY", "PRE", "VOICE", "K", "?", "BR", "I", "U" };

    private static string DropUnknownTags(string text)
    {
        var result = new System.Text.StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            int end = text[i] == '<' ? text.IndexOf('>', i + 1) : -1;
            if (end > 0)
            {
                string name = text[(i + 1)..end].TrimStart('/').Split(' ', '\n')[0];
                if (!s_knownTags.Contains(name))
                {
                    i = end;
                    continue;
                }
            }
            result.Append(text[i]);
        }
        return result.ToString();
    }
}

internal enum PagerEventKind
{
    Clear,
    Text,
    Voice,
    Code,
    Wait,
    End
}

internal readonly record struct PagerEvent(PagerEventKind Kind, DialogueStep Step = default);

/// <summary>Walks the steps of a block and says when to clear, run code and wait for the reader.</summary>
internal sealed class DialoguePager(IReadOnlyList<DialogueStep> steps)
{
    private bool _unread;
    private bool _clearPending;

    /// <summary>Index of the next step; with the block reference this is the reading position.</summary>
    public int Position { get; private set; }

    public PagerEvent Next()
    {
        while (Position < steps.Count)
        {
            DialogueStep step = steps[Position];
            if (step.Kind == DialogueStepKind.Text && _clearPending)
            {
                _clearPending = false;
                return new PagerEvent(PagerEventKind.Clear);
            }
            Position++;
            switch (step.Kind)
            {
                case DialogueStepKind.Text:
                    _unread = true;
                    return new PagerEvent(PagerEventKind.Text, step);
                case DialogueStepKind.Voice:
                    return new PagerEvent(PagerEventKind.Voice, step);
                case DialogueStepKind.Code:
                    return new PagerEvent(PagerEventKind.Code, step);
                case DialogueStepKind.Halt:
                case DialogueStepKind.PageBreak:
                    _clearPending |= step.Kind == DialogueStepKind.PageBreak;
                    if (_unread)
                    {
                        _unread = false;
                        return new PagerEvent(PagerEventKind.Wait);
                    }
                    break;
            }
        }
        if (_unread)
        {
            _unread = false;
            return new PagerEvent(PagerEventKind.Wait);
        }
        return new PagerEvent(PagerEventKind.End);
    }
}
