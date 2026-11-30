using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Lucide.Avalonia;
using StorageHub.Desktop.Localization;
using StorageHub.Desktop.Shell;
using StorageHub.Desktop.Views;
using Xunit;

namespace StorageHub.Desktop.Tests;

/// <summary>
/// StorageHub's own message box: the buttons a request produces, what each one answers, and what a
/// dismissal answers.
/// </summary>
/// <remarks>
/// Worth testing at this level because the dialog builds its buttons from the request rather than
/// declaring them, and because the answer a dismissed dialog gives is the one thing every call site
/// relies on without ever writing it down.
///
/// The tables that would read better as theory data are inside the methods instead: the vocabulary
/// is internal to the shell, and xUnit needs a public signature, so a theory parameter would mean
/// publishing four enums to satisfy a test runner.
/// </remarks>
public class DialogWindowTests
{
    private static DialogRequest Request(DialogButtons buttons, DialogChoice? fallback = null) => new()
    {
        Title = "StorageHub",
        Message = "Discard the queued transfers?",
        Buttons = buttons,
        Default = fallback
    };

    [AvaloniaFact]
    public void EachButtonSetProducesItsButtons()
    {
        (DialogButtons Buttons, int Expected)[] sets =
        [
            (DialogButtons.Ok, 1),
            (DialogButtons.OkCancel, 2),
            (DialogButtons.YesNo, 2),
            (DialogButtons.YesNoCancel, 3)
        ];

        foreach (var (buttons, expected) in sets)
        {
            var window = DialogWindow.For(Request(buttons));
            window.Show();

            Assert.Equal(expected, Actions(window).Children.Count);
        }
    }

    [AvaloniaFact]
    public void TheButtonsReadInTheLanguageTheShellIsSpeaking()
    {
        var window = DialogWindow.For(Request(DialogButtons.YesNoCancel));
        window.Show();

        Assert.Equal(
            [Ui.Dialogs.ButtonYes, Ui.Dialogs.ButtonNo, Ui.Dialogs.ButtonCancel],
            Actions(window).Children.OfType<Button>().Select(button => button.Content as string));

        // And one that says what it does says it in place of OK, drawn as the dialog's own.
        var named = DialogWindow.For(Request(DialogButtons.OkCancel) with { Accept = Ui.Transfer.ClearHistory });
        named.Show();

        Assert.Equal(
            [Ui.Transfer.ClearHistory, Ui.Dialogs.ButtonCancel],
            Actions(named).Children.OfType<Button>().Select(button => button.Content as string));
        Assert.Contains("primary", Button(named, Ui.Transfer.ClearHistory).Classes);
    }

    [AvaloniaFact]
    public void ClickingAButtonAnswersWithItsChoiceAndCloses()
    {
        var window = DialogWindow.For(Request(DialogButtons.YesNoCancel));
        window.Show();

        // The click handler is what answers, so raise the event the way input would.
        Button(window, Ui.Dialogs.ButtonNo)
            .RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(
                global::Avalonia.Controls.Button.ClickEvent));

        Assert.Equal(DialogChoice.No, window.Result);
        Assert.False(window.IsVisible);
    }

    /// <summary>
    /// A question with more answers than buttons shows them in a drop-down, starting on the one
    /// asked for, and reports the one shown when it is answered -- but not when it is cancelled.
    /// </summary>
    [AvaloniaFact]
    public void ADropDownReportsTheEntryShownWhenTheDialogIsAnswered()
    {
        int? reported = null;
        DialogWindow Open() => DialogWindow.For(Request(DialogButtons.OkCancel) with
        {
            Choices = ["Overwrite", "Skip", "Rename"],
            SelectedChoice = 1,
            ChoiceAnswered = index => reported = index
        });

        var window = Open();
        window.Show();
        var choices = window.GetControl<ComboBox>("PART_Choices");
        Assert.True(choices.IsVisible);
        Assert.Equal(1, choices.SelectedIndex);
        choices.SelectedIndex = 2;
        Button(window, Ui.Dialogs.ButtonOk)
            .RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
        Assert.Equal(2, reported);

        reported = null;
        var cancelled = Open();
        cancelled.Show();
        Button(cancelled, Ui.Dialogs.ButtonCancel)
            .RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
        Assert.Null(reported);

        var plain = DialogWindow.For(Request(DialogButtons.Ok));
        plain.Show();
        Assert.False(plain.GetControl<ComboBox>("PART_Choices").IsVisible);
    }

    /// <summary>
    /// A dismissed dialog answers the safe choice, not nothing.
    /// </summary>
    /// <remarks>
    /// This is the behaviour that lets 36 call sites treat "cancel" as "do nothing" without any of
    /// them handling the window being closed from the title bar.
    /// </remarks>
    [AvaloniaFact]
    public void AnUntouchedDialogAlreadyHoldsTheSafeAnswer()
    {
        (DialogButtons Buttons, DialogChoice Expected)[] sets =
        [
            (DialogButtons.Ok, DialogChoice.Ok),
            (DialogButtons.OkCancel, DialogChoice.Cancel),
            (DialogButtons.YesNo, DialogChoice.No),
            (DialogButtons.YesNoCancel, DialogChoice.Cancel)
        ];

        foreach (var (buttons, expected) in sets)
        {
            var window = DialogWindow.For(Request(buttons));
            window.Show();

            Assert.Equal(expected, window.Result);
        }
    }

    [AvaloniaFact]
    public void EscapeDismissesEvenAnAcknowledgement()
    {
        // MessageBoxButtons.OK has no Cancel for IsCancel to attach to, and a dialog that ignores
        // Escape is one people report as frozen.
        var window = DialogWindow.For(Request(DialogButtons.Ok));
        window.Show();

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);

        Assert.Equal(DialogChoice.Ok, window.Result);
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public void ADestructiveConfirmationCanRefuseToLetEnterAgreeToIt()
    {
        var window = DialogWindow.For(Request(DialogButtons.YesNo, DialogChoice.No));
        window.Show();

        // No is the default button, as MB_DEFBUTTON2 made it: Enter presses No, it is the accented
        // one, and the standing answer is No too.
        Assert.True(Button(window, Ui.Dialogs.ButtonNo).IsDefault);
        Assert.False(Button(window, Ui.Dialogs.ButtonYes).IsDefault);
        Assert.Contains("primary", Button(window, Ui.Dialogs.ButtonNo).Classes);
        Assert.Equal(DialogChoice.No, window.Result);

        // Without one, Enter answers yes.
        var plain = DialogWindow.For(Request(DialogButtons.YesNoCancel));
        plain.Show();
        Assert.True(Button(plain, Ui.Dialogs.ButtonYes).IsDefault);
    }

    [AvaloniaFact]
    public void TheDetailIsHiddenWhenThereIsNone()
    {
        var plain = DialogWindow.For(Request(DialogButtons.Ok));
        plain.Show();
        Assert.False(plain.GetControl<TextBlock>("PART_Detail").IsVisible);

        var detailed = DialogWindow.For(Request(DialogButtons.Ok) with { Detail = @"C:\work\a.shw" });
        detailed.Show();
        Assert.True(detailed.GetControl<TextBlock>("PART_Detail").IsVisible);
    }

    [AvaloniaFact]
    public void SeverityPicksTheIcon()
    {
        (DialogSeverity Severity, LucideIconKind Expected)[] sets =
        [
            (DialogSeverity.Information, LucideIconKind.Info),
            (DialogSeverity.Question, LucideIconKind.CircleQuestionMark),
            (DialogSeverity.Warning, LucideIconKind.TriangleExclamationPoint),
            (DialogSeverity.Error, LucideIconKind.CircleX)
        ];

        foreach (var (severity, expected) in sets)
        {
            var window = DialogWindow.For(Request(DialogButtons.Ok) with { Severity = severity });
            window.Show();

            Assert.Equal(expected, window.GetControl<LucideIcon>("PART_Icon").Kind);
        }
    }

    /// <summary>
    /// Renders each severity, in both appearances, for a human to look at.
    /// </summary>
    /// <remarks>
    /// Every visual defect found in this port so far -- a light default, a leaked ToString, a stock
    /// Fluent accent, a menu bar templated as a submenu, clipped headers, an empty menu -- was
    /// found by looking at a capture. None of them failed an assertion. Set STORAGEHUB_SHOT_DIR to
    /// keep the files.
    /// </remarks>
    [AvaloniaFact]
    public void TheDialogCanBePhotographedInBothAppearances()
    {
        (string Name, DialogRequest Request)[] cases =
        [
            ("question", Request(DialogButtons.YesNoCancel) with { Severity = DialogSeverity.Question }),
            ("warning", Request(DialogButtons.OkCancel) with
            {
                Severity = DialogSeverity.Warning,
                Detail = "3 transfers are still running.",
                CheckBoxLabel = Ui.Dialogs.DontShowWarningAgain
            }),
            ("error", Request(DialogButtons.Ok) with
            {
                Severity = DialogSeverity.Error,
                Detail = "The agent refused the connection: the named pipe was not found."
            }),
            ("information", Request(DialogButtons.Ok) with { Title = "Saved", Message = "Saved." }),
            ("hostkey", new DialogRequest
            {
                Title = Ui.Dialogs.VerifyHostKeyCaption,
                Message = Ui.Format(Ui.Dialogs.VerifyHostKeyPromptFormat, "ssh-ed25519",
                    "SHA256:nThbg6kXUpJWGl7E1IGOCspRomTxdCARLviKw6E5SY8"),
                Severity = DialogSeverity.Warning,
                Buttons = DialogButtons.YesNo,
                Default = DialogChoice.No
            })
        ];

        try
        {
            foreach (var variant in (ThemeVariant[])[ThemeVariant.Dark, ThemeVariant.Light])
            {
                global::Avalonia.Application.Current!.RequestedThemeVariant = variant;
                foreach (var (name, request) in cases)
                {
                    Photograph(name, request, variant);
                }
            }
        }
        finally
        {
            global::Avalonia.Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        }
    }

    /// <summary>
    /// Shows one request and checks it is drawn as a Windows message box is: as wide as its text
    /// between 360 and 520, and dense buttons at least 80 wide.
    /// </summary>
    private static void Photograph(string name, DialogRequest request, ThemeVariant variant)
    {
        var window = DialogWindow.For(request);
        window.Show();
        window.UpdateLayout();

        var width = window.ClientSize.Width;
        Assert.InRange(width, 360, 520);
        foreach (var button in Actions(window).Children.OfType<Button>())
        {
            Assert.InRange(button.Bounds.Height, 22, 28);
            Assert.True(button.Bounds.Width >= 80, $"{button.Content} is {button.Bounds.Width} wide");
        }

        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);

        var directory = Environment.GetEnvironmentVariable("STORAGEHUB_SHOT_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        var appearance = variant == ThemeVariant.Light ? "light" : "dark";
        using var stream = File.Create(Path.Combine(directory, $"dialog-{appearance}-{name}.png"));
        frame!.Save(stream, new global::Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    private static StackPanel Actions(DialogWindow window) =>
        window.GetControl<StackPanel>("PART_Actions");

    private static Button Button(DialogWindow window, string label) =>
        Actions(window).Children.OfType<Button>().Single(button => (string?)button.Content == label);
}
