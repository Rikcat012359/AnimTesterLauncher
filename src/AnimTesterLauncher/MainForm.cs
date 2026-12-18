using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Windows.Forms;
using AnimTesterLauncher.Services;

namespace AnimTesterLauncher;

internal sealed class LauncherSettings
{
    public string GameFolder { get; set; } = string.Empty;
    public string UserDataFolder { get; set; } = string.Empty;
}

public sealed class MainForm : Form
{
    private readonly TextBox _gameFolderText = new();
    private readonly TextBox _userDataFolderText = new();
    private readonly Label _statusLabel = new();
    private readonly Button _installButton = new();
    private readonly Button _launchButton = new();
    private readonly string _settingsFile;

    public MainForm()
    {
        Text = "Anim-Tester Launcher";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(780, 490);
        Size = new Size(850, 510);
        Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        BackColor = Color.FromArgb(245, 247, 250);

        string settingsDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AnimTesterLauncher");
        _settingsFile = Path.Combine(settingsDirectory, "settings.json");

        BuildInterface();
        LoadSettings();
        RefreshStatus();
    }

    private void BuildInterface()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(22),
            BackColor = BackColor
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 94));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 94));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));

        var heading = new Panel { Dock = DockStyle.Fill };
        var title = new Label
        {
            Text = "Anim-Tester Launcher",
            Font = new Font("Segoe UI Semibold", 18F, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(0, 0),
            ForeColor = Color.FromArgb(28, 35, 48)
        };
        var subtitle = new Label
        {
            Text = "Inicia o SM64CoopDX original e gerencia somente a pasta do Anim-Tester.",
            AutoSize = true,
            Location = new Point(2, 38),
            ForeColor = Color.FromArgb(90, 99, 112)
        };
        heading.Controls.Add(title);
        heading.Controls.Add(subtitle);
        root.Controls.Add(heading, 0, 0);

        root.Controls.Add(BuildPathGroup(
            "1. Pasta do jogo (onde está sm64coopdx.exe)",
            _gameFolderText,
            BrowseGameFolder), 0, 1);

        root.Controls.Add(BuildPathGroup(
            "2. Pasta de dados detectada no AppData",
            _userDataFolderText,
            BrowseUserDataFolder), 0, 2);

        _statusLabel.Dock = DockStyle.Fill;
        _statusLabel.AutoSize = false;
        _statusLabel.Padding = new Padding(12);
        _statusLabel.BackColor = Color.White;
        _statusLabel.ForeColor = Color.FromArgb(55, 64, 78);
        _statusLabel.BorderStyle = BorderStyle.FixedSingle;
        _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        root.Controls.Add(_statusLabel, 0, 3);

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(0, 8, 0, 0)
        };

        _launchButton.Text = "Iniciar SM64CoopDX";
        _launchButton.Width = 180;
        _launchButton.Height = 36;
        _launchButton.BackColor = Color.FromArgb(38, 105, 190);
        _launchButton.ForeColor = Color.White;
        _launchButton.FlatStyle = FlatStyle.Flat;
        _launchButton.FlatAppearance.BorderSize = 0;
        _launchButton.Click += (_, _) => LaunchGame();

        _installButton.Text = "Instalar / atualizar Anim-Tester";
        _installButton.Width = 220;
        _installButton.Height = 36;
        _installButton.Click += (_, _) => InstallMod();

        var openDataButton = new Button
        {
            Text = "Abrir AppData",
            Width = 115,
            Height = 36
        };
        openDataButton.Click += (_, _) => OpenSelectedFolder(_userDataFolderText.Text);

        var openGameButton = new Button
        {
            Text = "Abrir pasta do jogo",
            Width = 145,
            Height = 36
        };
        openGameButton.Click += (_, _) => OpenSelectedFolder(_gameFolderText.Text);

        actions.Controls.Add(_launchButton);
        actions.Controls.Add(_installButton);
        actions.Controls.Add(openDataButton);
        actions.Controls.Add(openGameButton);
        root.Controls.Add(actions, 0, 4);

        Controls.Add(root);
    }

    private Control BuildPathGroup(string title, TextBox textBox, Action browseAction)
    {
        var group = new GroupBox
        {
            Text = title,
            Dock = DockStyle.Fill,
            ForeColor = Color.FromArgb(50, 59, 74),
            Padding = new Padding(10, 8, 10, 8)
        };

        textBox.ReadOnly = true;
        textBox.Location = new Point(12, 28);
        textBox.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
        textBox.Width = 650;
        textBox.Height = 26;
        textBox.TextChanged += (_, _) => RefreshStatus();

        var browse = new Button
        {
            Text = "Selecionar...",
            Width = 105,
            Height = 28,
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        browse.Location = new Point(670, 27);
        browse.Click += (_, _) => browseAction();

        group.Controls.Add(textBox);
        group.Controls.Add(browse);
        group.Resize += (_, _) =>
        {
            textBox.Width = Math.Max(250, group.ClientSize.Width - 145);
            browse.Left = group.ClientSize.Width - browse.Width - 12;
        };
        return group;
    }

    private void BrowseGameFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Selecione a pasta que contém sm64coopdx.exe.",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            InitialDirectory = ExistingOrFallback(_gameFolderText.Text)
        };

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _gameFolderText.Text = dialog.SelectedPath;
            SaveSettings();
            RefreshStatus();
        }
    }

    private void BrowseUserDataFolder()
    {
        string expected;
        try
        {
            expected = Sm64CoopDxPaths.GetNativeUserDataFolder();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Não foi possível detectar o AppData", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        using var dialog = new FolderBrowserDialog
        {
            Description = "Selecione a pasta de dados que o SM64CoopDX realmente utiliza.",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            InitialDirectory = Directory.Exists(expected)
                ? expected
                : Path.GetDirectoryName(expected) ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
        };

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _userDataFolderText.Text = dialog.SelectedPath;
            SaveSettings();
            RefreshStatus();
        }
    }

    private void LaunchGame()
    {
        try
        {
            string gameFolder = _gameFolderText.Text.Trim();
            string userDataFolder = _userDataFolderText.Text.Trim();
            string? executable = Sm64CoopDxPaths.FindGameExecutable(gameFolder);

            if (executable is null)
            {
                MessageBox.Show(this,
                    "Não encontrei sm64coopdx.exe na pasta selecionada. Escolha a pasta correta do jogo.",
                    "Executável não encontrado", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!Sm64CoopDxPaths.IsNativeUserDataFolder(userDataFolder, out string expected))
            {
                MessageBox.Show(this,
                    $"A pasta escolhida não corresponde à pasta de dados que o SM64CoopDX resolve automaticamente.\n\nPasta esperada:\n{expected}\n\nSelecione essa pasta para evitar que o mod seja instalado em um diretório que o jogo não lê.",
                    "Pasta AppData incompatível", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SaveSettings();

            // Install/update the bundled mod in the game's native user mods folder.
            // Other mods are left untouched; the player still enables this mod in-game.
            bool installedNow = false;
            if (ModInstaller.IsBundledModReady())
            {
                ModInstaller.InstallOrUpdate(userDataFolder);
                installedNow = true;
            }

            Process process = GameLauncher.StartOriginalGame(executable);
            string modStatus = installedNow
                ? "Anim-Tester instalado/atualizado. Ative-o em Mods & Gamemodes."
                : ModInstaller.IsInstalled(userDataFolder)
                    ? "Anim-Tester já está instalado. Ative-o em Mods & Gamemodes."
                    : "Anim-Tester não foi encontrado; use Instalar / atualizar Anim-Tester.";
            _statusLabel.Text = $"SM64CoopDX iniciado.\\r\\nExecutável: {executable}\\r\\nProcesso: {process.Id}\\r\\n{modStatus}\\r\\nApós entrar e sincronizar, use /anim-test para abrir o teste.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Falha ao iniciar", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void InstallMod()
    {
        try
        {
            string userDataFolder = _userDataFolderText.Text.Trim();
            if (!Sm64CoopDxPaths.IsNativeUserDataFolder(userDataFolder, out string expected))
            {
                MessageBox.Show(this, $"Selecione a pasta de dados detectada pelo jogo:\n{expected}",
                    "Pasta AppData incompatível", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            ModInstaller.InstallOrUpdate(userDataFolder);
            MessageBox.Show(this,
                "Anim-Tester copiado para a pasta de mods do usuário. Nenhuma outra pasta de mod foi alterada.",
                "Instalação concluída", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshStatus();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Falha ao instalar o mod", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void RefreshStatus()
    {
        string gameFolder = _gameFolderText.Text.Trim();
        string userDataFolder = _userDataFolderText.Text.Trim();
        string? exe = Sm64CoopDxPaths.FindGameExecutable(gameFolder);
        bool nativeDataPath = false;
        string expected = "não foi possível detectar";

        try
        {
            nativeDataPath = Sm64CoopDxPaths.IsNativeUserDataFolder(userDataFolder, out expected);
        }
        catch
        {
            nativeDataPath = false;
        }

        bool bundledMod = ModInstaller.IsBundledModReady();
        bool installedMod = !string.IsNullOrWhiteSpace(userDataFolder) && ModInstaller.IsInstalled(userDataFolder);

        _launchButton.Enabled = exe is not null && nativeDataPath;
        _installButton.Enabled = bundledMod && nativeDataPath;

        var lines = new List<string>
        {
            exe is null ? "Jogo: selecione a pasta que contém sm64coopdx.exe." : $"Jogo: executável encontrado ({Path.GetFileName(exe)}).",
            nativeDataPath ? $"AppData: selecionado corretamente ({userDataFolder})." : $"AppData: selecione a pasta detectada pelo jogo ({expected})."
        };

        if (installedMod)
        {
            lines.Add("Anim-Tester: já existe em mods\\anim-tester na pasta selecionada.");
        }
        else if (bundledMod)
        {
            lines.Add("Anim-Tester: pronto para instalar a partir do pacote do launcher.");
        }
        else
        {
            lines.Add("Anim-Tester: o main.lua original ainda não está incluído em mods\\anim-tester; a instalação ficará desabilitada.");
        }

        lines.Add("O launcher não altera o EXE original nem tenta esconder mods do servidor.");
        _statusLabel.Text = string.Join(Environment.NewLine, lines);
    }

    private void OpenSelectedFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (!Directory.Exists(path))
        {
            MessageBox.Show(this, "A pasta ainda não existe.", "Pasta não encontrada", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Não foi possível abrir a pasta", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsFile))
            {
                LauncherSettings? settings = JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(_settingsFile));
                if (settings is not null)
                {
                    _gameFolderText.Text = settings.GameFolder;
                    _userDataFolderText.Text = settings.UserDataFolder;
                }
            }
        }
        catch
        {
            // A damaged settings file must not prevent the launcher from opening.
        }

        if (string.IsNullOrWhiteSpace(_userDataFolderText.Text))
        {
            try
            {
                _userDataFolderText.Text = Sm64CoopDxPaths.GetNativeUserDataFolder();
            }
            catch
            {
                _userDataFolderText.Text = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "sm64coopdx");
            }
        }
    }

    private void SaveSettings()
    {
        try
        {
            string? directory = Path.GetDirectoryName(_settingsFile);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var settings = new LauncherSettings
            {
                GameFolder = _gameFolderText.Text.Trim(),
                UserDataFolder = _userDataFolderText.Text.Trim()
            };
            File.WriteAllText(_settingsFile, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Não foi possível salvar as pastas selecionadas.\n{ex.Message}",
                "Aviso", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static string ExistingOrFallback(string path)
    {
        if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
        {
            return path;
        }

        return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    }
}
