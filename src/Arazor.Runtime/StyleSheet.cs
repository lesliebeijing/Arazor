using System;
using Avalonia.Styling;

namespace Arazor.Runtime;

/// <summary>
/// A style sheet file (a <c>.arazor</c> with a <c>@style</c> block and no root element) as what is added where styles
/// go: the application's <c>Styles</c>, a window's. Like any <c>Styles</c>, one instance belongs to one host. The
/// generator makes a class of it whose <see cref="Fill"/> is its rules. Under hot reload (<see cref="HotReload"/>)
/// the instance stays where it was added: the new version of the class is made, and from then on its rules are what
/// the instance shows.
/// </summary>
public abstract class StyleSheet : Styles
{
    /// <summary>Where the rules go: this one, or — for the instance the new version of a class is — the sheet it makes the rules of.</summary>
    private Styles _target = null!;

    /// <summary>What was put in <see cref="_target"/> the time before; it gives way to what comes next.</summary>
    private Style[]? _shown;

    /// <summary>Whose code made what this sheet shows: itself, or the instance of the new version of its class.</summary>
    private StyleSheet? _filler;

    /// <summary>Owns the effects the rules are made in: they stop observing what they read when the sheet is let go of.</summary>
    public ReactiveScope Scope { get; private set; }

    protected StyleSheet()
    {
        _target = this;
        Scope = NewScope();
        if (HotReload.Tracking) HotReload.TrackSheet(this);
        ShowBy(this);
    }

    /// <summary>
    /// The rules of the sheet. The generator writes it as what the <c>@style</c> block says, inside an effect of
    /// <see cref="Scope"/> that calls <see cref="__show"/>: a rule made from state is made anew when that changes.
    /// It runs from the constructor of the sheet, so a class written by hand must not read in it anything of its
    /// own that is initialised after the base constructor is (a field of the derived class); <see cref="Scope"/> is.
    /// </summary>
    protected abstract void Fill();

    /// <summary>Puts these rules where the sheet is shown, in the place of those shown the time before.</summary>
    protected void __show(params Style[] rules) => ArazorStyles.Show(_target, ref _shown, rules);

    /// <summary>
    /// What the <c>@theme</c> block of the sheet says: the design variables of the application. The generator writes the
    /// call in <see cref="Fill"/>. Said for the sheet a host holds (not the new version of the class that fills it under
    /// hot reload), so that what it says anew takes the place of what it said before.
    /// </summary>
    protected void __theme(params (string Name, string Light, string? Dark)[] variables) => ThemeVariables.Say(_target, variables);

    /// <summary>
    /// Hot reload: the new version of the class of this sheet is <paramref name="newer"/>. What the new one made for
    /// itself when it was made goes, and its rules are what this sheet shows from now on.
    /// </summary>
    internal void RefilledBy(StyleSheet newer)
    {
        // Made by its constructor, for nobody: taken back, with the effects that made it.
        newer.Scope.Dispose();
        newer.Scope = NewScope();
        newer._shown = null;
        newer._filler = null;
        newer.Clear();
        ShowBy(newer);
    }

    /// <summary>
    /// Lets the effects the rules are made in go (its own, or those of the version that fills it): the window that showed
    /// this sheet has closed, and nothing is read for its rules from then on.
    /// </summary>
    internal void Release()
    {
        Scope.Dispose();
        _filler?.Scope.Dispose();
    }

    /// <summary>
    /// True of an instance that makes the rules of another sheet, the way the new version of a class does under hot
    /// reload: it is in no host of its own, and nothing is reloaded for it.
    /// </summary>
    internal bool IsFiller => !ReferenceEquals(_target, this);

    /// <summary>
    /// The type of the class whose code makes what this sheet shows: its own, or that of the version that fills it
    /// (<see cref="RefilledBy"/>). A reload that names that version again has nothing to do.
    /// </summary>
    internal Type? FilledBy => _filler?.GetType();

    /// <summary>The effects of a sheet run where its rules are shown: on the UI thread, whatever thread writes what a rule reads.</summary>
    private static ReactiveScope NewScope()
    {
        var scope = new ReactiveScope();
        scope.BindTo(UiDispatcher.Instance);
        return scope;
    }

    /// <summary>
    /// Has <paramref name="by"/> make what this sheet shows. What was shown before goes, and with it the effects
    /// of whoever made it — the ones this sheet made itself with, the first time another makes them — so that
    /// nothing of it can put anything back.
    /// </summary>
    private void ShowBy(StyleSheet by)
    {
        if (_filler is { } before)
        {
            before.Scope.Cancel();
            before.Scope.Dispose();
            before._target = before;
        }
        // What the variables of the theme are is said by the code that fills a sheet (its __theme): what was said before
        // gives way, and so does what the filler said for itself when it was made, before it filled anyone.
        ThemeVariables.Forget(this);
        ThemeVariables.Forget(by);
        _shown = null;
        Clear();
        _filler = by;
        by._target = this;
        by.Fill();
    }
}

/// <summary>What shows style rules, on a component (<c>ArazorComponent.__styles</c>) and in a style sheet.</summary>
internal static class ArazorStyles
{
    /// <summary>Puts the rules where the owner shows its styles, in the place of those put there the time before.</summary>
    public static void Show(Styles where, ref Style[]? shown, Style[] rules)
    {
        if (shown is { } before) where.RemoveAll(before);
        if (rules.Length > 0) where.AddRange(rules);
        shown = rules;
    }
}
