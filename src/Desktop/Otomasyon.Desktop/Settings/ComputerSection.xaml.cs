using System.Windows.Controls;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Windows;

namespace Otomasyon.Desktop.Settings;

/// <summary>What the server knows this computer by, and the way to be rid of it.</summary>
internal sealed partial class ComputerSection : UserControl
{
    private readonly DesktopSignIn signIn;
    private readonly Questions questions;

    public ComputerSection(DesktopSignIn signIn, Questions questions)
    {
        this.signIn = signIn;
        this.questions = questions;
        InitializeComponent();
        ComputerName.Text = signIn.ComputerName;
        ForgetButton.Click += (_, _) => Forget();
    }

    private async void Forget()
    {
        ForgetButton.IsEnabled = false;
        try
        {
            if (!await questions.AskAsync(new Question(ProgramTexts.ForgetQuestion, ProgramTexts.ForgetText, ProgramTexts.DoForget)))
            {
                return;
            }

            if (signIn.ForgetThisComputer())
            {
                Note.Say(ProgramTexts.ComputerForgotten, NoteKind.Fine);
            }
            else
            {
                Note.Say(ProgramTexts.ComputerNotForgotten, NoteKind.Error);
            }
        }
        finally
        {
            ForgetButton.IsEnabled = true;
            // Switched off it has lost the keyboard.
            ForgetButton.Focus();
        }
    }
}
