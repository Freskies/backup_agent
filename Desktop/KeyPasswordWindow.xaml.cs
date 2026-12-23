using System.Windows;

namespace BackupAgent;

public partial class KeyPasswordWindow
{
	internal KeyPasswordWindow(Window owner, bool create)
	{
		InitializeComponent();
		Owner = owner;
		Confirmation.Visibility = create ? Visibility.Visible : Visibility.Collapsed;
		Secret.Focus();
	}

	private void Accept(object sender, RoutedEventArgs e)
	{
		if (string.IsNullOrWhiteSpace(Secret.Password))
			Error.Text = "Inserisci la password.";
		else switch (Confirmation.IsVisible)
		{
			case true when Secret.Password.Length < 12:
				Error.Text = "Usa almeno 12 caratteri.";
				break;
			case true when Secret.Password != Repeat.Password:
				Error.Text = "Le password non coincidono.";
				break;
			default:
				DialogResult = true;
				break;
		}
	}

	internal string? Prompt()
	{
		try { return ShowDialog() == true ? Secret.Password : null; }
		finally
		{
			Secret.Clear();
			Repeat.Clear();
		}
	}
}
