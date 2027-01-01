using System.Windows.Automation;
using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.SignIn;

/// <summary>Who signs in: the people this computer knows, to be clicked.</summary>
internal sealed partial class PeopleCard : SignInStep
{
    public PeopleCard(IReadOnlyList<Person> people)
    {
        InitializeComponent();
        foreach (var person in people)
        {
            var row = new PersonRow(person);
            row.Chosen += () => Chosen?.Invoke(person);
            row.Left += () => Left?.Invoke(person);
            Rows.Children.Add(row);
        }

        AutomationProperties.SetName(Other, ProgramTexts.OtherUser);
        Other.Click += (_, _) => OtherChosen?.Invoke();
    }

    public event Action<Person>? Chosen;

    /// <summary>Somebody is to go from the list.</summary>
    public event Action<Person>? Left;

    public event Action? OtherChosen;

    public override bool IsInUse => false;

    protected override Note Outcome => Note;

    public override void TakeFocus()
    {
        if (Rows.Children is [PersonRow first, ..])
        {
            first.TakeFocus();
        }
        else
        {
            Other.Focus();
        }
    }
}
