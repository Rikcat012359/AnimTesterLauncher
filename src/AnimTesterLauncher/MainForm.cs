using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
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
    private const string SoloSimulationCommand = "/anim-test-simulate-approval";

    private readonly TextBox _gameFolderText = new();
    private readonly TextBox _userDataFolderText = new();
    private readonly Label _statusLabel = new();
    private readonly Label _gameProcessLabel = new();
    private readonly Label _simulationStatusLabel = new();
    private readonly Button _installButton = new();
    private readonly Button _launchButton = new();
    private readonly Button _focusGameButton = new();
    private readonly Button _simulateApprovalButton = new();
    private readonly Button _copySimulationCommandButton = new();
    private readonly NumericUpDown _simulationPlayerCount = new();
    private readonly string _settingsFile;
    private readonly System.Windows.Forms.Timer _statusTimer = new();

    public MainForm()
    {
        Text = "SM64CoopDX Controller";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(860, 660);
        Size = new Size(960, 730);
        Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        BackColor = Color.FromArgb(245, 247, 250);

        string settingsDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AnimTesterLauncher");
        _settingsFile = Path.Combine(settingsDirectory, "settings.json");

        BuildInterface();
        ApplyDarkGreenTheme(this);
        LoadSettings();
        RefreshStatus();
        RefreshGameProcessStatus();

        _statusTimer.Interval = 1000;
        _statusTimer.Tick += (_, _) => RefreshGameProcessStatus();
        _statusTimer.Start();
        FormClosed += (_, _) => _statusTimer.Stop();
    }

    private void BuildInterface()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 7,
            Padding = new Padding(20),
            BackColor = BackColor
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 82));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 82));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 112));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));

        var heading = new Panel { Dock = DockStyle.Fill };
        var title = new Label
        {
            Text = "SM64CoopDX Controller",
            Font = new Font("Segoe UI Semibold", 18F, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(0, 0),
            ForeColor = Color.FromArgb(28, 35, 48)
        };
        var subtitle = new Label
        {
            Text = "Launcher extensível: instalação do Anim-Tester, monitoramento do jogo e ferramentas de teste.",
            AutoSize = true,
            Location = new Point(2, 36),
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

        root.Controls.Add(BuildGameProcessPanel(), 0, 3);
        root.Controls.Add(BuildSimulationPanel(), 0, 4);

        _statusLabel.Dock = DockStyle.Fill;
        _statusLabel.AutoSize = false;
        _statusLabel.Padding = new Padding(12);
        _statusLabel.BackColor = Color.White;
        _statusLabel.ForeColor = Color.FromArgb(55, 64, 78);
        _statusLabel.BorderStyle = BorderStyle.FixedSingle;
        _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        root.Controls.Add(_statusLabel, 0, 5);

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
        _launchButton.Click += async (_, _) => await UpdateModsAndLaunchGameAsync();

        _installButton.Text = "Atualizar mods + iniciar jogo";
        _installButton.Width = 245;
        _installButton.Height = 36;
        _installButton.Click += async (_, _) => await UpdateModsAndLaunchGameAsync();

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
        root.Controls.Add(actions, 0, 6);

        Controls.Add(root);
    }

    private Control BuildGameProcessPanel()
    {
        var group = new GroupBox
        {
            Text = "3. Estado do SM64CoopDX",
            Dock = DockStyle.Fill,
            ForeColor = Color.FromArgb(50, 59, 74),
            Padding = new Padding(10, 6, 10, 6)
        };

        _gameProcessLabel.AutoSize = false;
        _gameProcessLabel.Location = new Point(12, 25);
        _gameProcessLabel.Size = new Size(650, 25);
        _gameProcessLabel.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
        _gameProcessLabel.ForeColor = Color.FromArgb(55, 64, 78);

        _focusGameButton.Text = "Focar jogo";
        _focusGameButton.Size = new Size(115, 28);
        _focusGameButton.Location = new Point(680, 23);
        _focusGameButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _focusGameButton.Enabled = false;
        _focusGameButton.Click += (_, _) => FocusGame();

        var inspectButton = new Button
        {
            Text = "Inspecionar memória", Size = new Size(150, 28),
            Location = new Point(515, 23), Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        inspectButton.Click += (_, _) => OpenMemoryInspector();

        group.Controls.Add(_gameProcessLabel);
        group.Controls.Add(_focusGameButton);
        group.Controls.Add(inspectButton);
        group.Resize += (_, _) =>
        {
            _gameProcessLabel.Width = Math.Max(220, group.ClientSize.Width - 330);
            _focusGameButton.Left = group.ClientSize.Width - _focusGameButton.Width - 12;
            inspectButton.Left = group.ClientSize.Width - inspectButton.Width - _focusGameButton.Width - 22;
        };
        return group;
    }

    private Control BuildSimulationPanel()
    {
        var group = new GroupBox
        {
            Text = "4. Simulação de aprovação (somente teste local)",
            Dock = DockStyle.Fill,
            ForeColor = Color.FromArgb(50, 59, 74),
            Padding = new Padding(10, 6, 10, 6)
        };

        var controls = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 40,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(4, 3, 0, 0)
        };

        var playersLabel = new Label
        {
            Text = "Jogadores simulados:",
            AutoSize = true,
            Margin = new Padding(0, 7, 4, 0),
            ForeColor = Color.FromArgb(55, 64, 78)
        };

        _simulationPlayerCount.Minimum = 1;
        _simulationPlayerCount.Maximum = 16;
        _simulationPlayerCount.Value = 1;
        _simulationPlayerCount.Width = 55;
        _simulationPlayerCount.Margin = new Padding(0, 2, 10, 0);

        _simulateApprovalButton.Text = "Simular 100% no Launcher";
        _simulateApprovalButton.Width = 190;
        _simulateApprovalButton.Height = 30;
        _simulateApprovalButton.Margin = new Padding(0, 0, 8, 0);
        _simulateApprovalButton.Click += (_, _) => SimulateApprovalLocally();

        _copySimulationCommandButton.Text = "Copiar comando para teste solo";
        _copySimulationCommandButton.Width = 220;
        _copySimulationCommandButton.Height = 30;
        _copySimulationCommandButton.Margin = new Padding(0, 0, 8, 0);
        _copySimulationCommandButton.Click += (_, _) => CopySoloSimulationCommand();

        controls.Controls.Add(playersLabel);
        controls.Controls.Add(_simulationPlayerCount);
        controls.Controls.Add(_simulateApprovalButton);
        controls.Controls.Add(_copySimulationCommandButton);

        _simulationStatusLabel.Dock = DockStyle.Fill;
        _simulationStatusLabel.Padding = new Padding(5, 4, 5, 0);
        _simulationStatusLabel.ForeColor = Color.FromArgb(90, 99, 112);
        _simulationStatusLabel.Text = "Nenhuma simulação executada. A simulação do Launcher não envia votos nem altera o estado do jogo.";

        group.Controls.Add(_simulationStatusLabel);
        group.Controls.Add(controls);
        return group;
    }

    private Control BuildPathGroup(string title, TextBox textBox, Action browseAction)
    {
        var group = new GroupBox
        {
            Text = title,
            Dock = DockStyle.Fill,
            ForeColor = Color.FromArgb(50, 59, 74),
            Padding = new Padding(10, 6, 10, 6)
        };

        textBox.ReadOnly = true;
        textBox.Location = new Point(12, 25);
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
        browse.Location = new Point(670, 23);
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
            string? executable = Sm64CoopDxPaths.FindGameExecutable(gameFolder);

            if (executable is null)
            {
                MessageBox.Show(this,
                    "Não encontrei sm64coopdx.exe na pasta selecionada. Escolha a pasta correta do jogo.",
                    "Executável não encontrado", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            GameProcessMonitor.GetStatusText(out bool isRunning);
            if (isRunning)
            {
                GameProcessMonitor.TryFocus(out string focusMessage);
                _statusLabel.Text = "SM64CoopDX já está em execução. " + focusMessage;
                return;
            }

            // Starting the game never depends on an internet request.
            using Process process = GameLauncher.StartOriginalGame(executable);
            WriteLauncherLog("Game started without waiting for remote updates. PID=" + process.Id);
            _statusLabel.Text = $"SM64CoopDX iniciado sem atualização remota.\r\nExecutável: {executable}\r\nProcesso: {process.Id}\r\nUse \"Atualizar mods + iniciar jogo\" para baixar as versões verificadas do GitHub antes da próxima inicialização.";
            RefreshGameProcessStatus();
        }
        catch (Exception ex)
        {
            WriteLauncherLog("Failed to start SM64CoopDX.", ex);
            MessageBox.Show(this, ex.Message, "Falha ao iniciar SM64CoopDX", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task UpdateModsAndLaunchGameAsync()
    {
        string? executable = null;
        string userDataFolder = _userDataFolderText.Text.Trim();

        try
        {
            executable = Sm64CoopDxPaths.FindGameExecutable(_gameFolderText.Text.Trim());
            if (executable is null)
            {
                MessageBox.Show(this,
                    "Não encontrei sm64coopdx.exe na pasta selecionada.",
                    "Executável não encontrado", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!Sm64CoopDxPaths.IsNativeUserDataFolder(userDataFolder, out string expected))
            {
                MessageBox.Show(this, $"Selecione a pasta de dados detectada pelo jogo:\n{expected}",
                    "Pasta AppData incompatível", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SaveSettings();
            _installButton.Enabled = false;
            _launchButton.Enabled = false;
            _statusLabel.Text = "Baixando o manifesto atual e verificando os scripts Lua do GitHub...";
            WriteLauncherLog("Starting GitHub mod update.");

            Exception? updateError = null;
            string updateResult = string.Empty;
            try
            {
                updateResult = await GitHubModLoader.InstallOrUpdateAllAsync(userDataFolder);
                WriteLauncherLog(updateResult);
            }
            catch (Exception ex)
            {
                updateError = ex;
                WriteLauncherLog("GitHub mod update failed. The launcher will still start the game.", ex);
            }

            GameProcessMonitor.GetStatusText(out bool gameAlreadyRunning);
            int? processId = null;
            if (!gameAlreadyRunning)
            {
                using Process process = GameLauncher.StartOriginalGame(executable);
                processId = process.Id;
                WriteLauncherLog("Game started after update attempt. PID=" + process.Id);
            }
            else
            {
                GameProcessMonitor.TryFocus(out _);
            }

            if (updateError is not null)
            {
                string message = gameAlreadyRunning
                    ? "O SM64CoopDX já estava aberto. A atualização falhou; os mods locais foram preservados.\r\n\r\n"
                    : "O SM64CoopDX foi iniciado mesmo com a falha de atualização. Os arquivos locais anteriores foram preservados.\r\n\r\n";
                message += "Erro ao baixar/verificar os mods: " + updateError.Message +
                    "\r\n\r\nLog: " + GetLauncherLogPath();
                _statusLabel.Text = message;
                MessageBox.Show(this, message, "Atualização do GitHub falhou", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            else
            {
                string message = gameAlreadyRunning
                    ? updateResult + "\r\n\r\nO jogo já estava aberto; feche e abra novamente para carregar os arquivos atualizados."
                    : updateResult + "\r\n\r\nSM64CoopDX iniciado. Ative Speedometer e Anim-Tester em Mods & Gamemodes.";
                if (processId.HasValue)
                {
                    message += "\r\nProcesso: " + processId.Value;
                }
                _statusLabel.Text = message;
                MessageBox.Show(this, message, "Atualização concluída", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        catch (Exception ex)
        {
            WriteLauncherLog("Launcher could not complete update-and-start operation.", ex);
            MessageBox.Show(this, ex.Message + "\r\n\r\nLog: " + GetLauncherLogPath(),
                "Falha ao atualizar/iniciar", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            RefreshStatus();
            RefreshGameProcessStatus();
        }
    }

    private void FocusGame()
    {
        if (GameProcessMonitor.TryFocus(out string message))
        {
            _gameProcessLabel.Text = message;
        }
        else
        {
            MessageBox.Show(this, message, "Não foi possível focar o jogo", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshGameProcessStatus();
        }
    }

    private void SimulateApprovalLocally()
    {
        int total = (int)_simulationPlayerCount.Value;
        int required = (int)Math.Ceiling(total * 0.75);
        _simulationStatusLabel.Text =
            $"Simulação concluída no Launcher: {total}/{total} aprovações (mínimo necessário: {required}/{total}).\r\n" +
            "Isto testa apenas a interface do Launcher: não envia votos, não injeta código e não libera o menu dentro do jogo.";
    }

    private void CopySoloSimulationCommand()
    {
        try
        {
            Clipboard.SetText(SoloSimulationCommand);
            bool focused = GameProcessMonitor.TryFocus(out string focusMessage);
            string extra = focused
                ? "\r\nA janela do SM64CoopDX foi focada; cole o comando no chat do jogo."
                : "\r\n" + focusMessage + " Abra o jogo e cole o comando no chat.";

            MessageBox.Show(this,
                "Comando copiado:\r\n" + SoloSimulationCommand + extra +
                "\r\n\r\nNo Lua, ele só simula aprovação em uma sala sincronizada com exatamente um jogador. Em salas com outras pessoas, a votação real de 75% continua obrigatória.",
                "Comando de teste solo", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Não foi possível copiar o comando.\n{ex.Message}",
                "Falha ao copiar", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void RefreshGameProcessStatus()
    {
        string status = GameProcessMonitor.GetStatusText(out bool isRunning);
        _gameProcessLabel.Text = status;
        _focusGameButton.Enabled = isRunning;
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

        bool animTesterInstalled = !string.IsNullOrWhiteSpace(userDataFolder)
            && GitHubModLoader.IsInstalled(userDataFolder, "anim-tester");
        bool speedometerInstalled = !string.IsNullOrWhiteSpace(userDataFolder)
            && GitHubModLoader.IsInstalled(userDataFolder, "speedometer");
        bool memoryBridgeInstalled = !string.IsNullOrWhiteSpace(userDataFolder)
            && GitHubModLoader.IsInstalled(userDataFolder, "coopdx-memory-bridge");

        _launchButton.Enabled = exe is not null && nativeDataPath;
        _installButton.Enabled = nativeDataPath && exe is not null;

        var lines = new List<string>
        {
            exe is null ? "Jogo: selecione a pasta que contém sm64coopdx.exe." : $"Jogo: executável encontrado ({Path.GetFileName(exe)}).",
            nativeDataPath ? $"AppData: selecionado corretamente ({userDataFolder})." : $"AppData: selecione a pasta detectada pelo jogo ({expected}).",
            animTesterInstalled ? "Anim-Tester: revisão aprovada do GitHub instalada." : "Anim-Tester: ausente ou diferente da revisão aprovada.",
            speedometerInstalled ? "Speedometer: revisão aprovada do GitHub instalada." : "Speedometer: ausente ou diferente da revisão aprovada.",
            memoryBridgeInstalled ? "CoopDX Memory Bridge: telemetria pronta para o inspetor." : "CoopDX Memory Bridge: será instalado pelo botão de atualização."
        };

        lines.Add("Iniciar SM64CoopDX não depende de internet; o botão Atualizar também inicia o jogo.");
        lines.Add("Atualizações são registradas em %LocalAppData%\\AnimTesterLauncher\\launcher.log.");
        lines.Add("O SM64CoopDX ainda exige habilitar cada mod em Mods & Gamemodes.");
        lines.Add("O inspetor só grava na memória quando Permitir edição está ativo e cada gravação é confirmada.");
        _statusLabel.Text = string.Join(Environment.NewLine, lines);
    }

    private void OpenMemoryInspector()
    {
        using var inspector = new MemoryInspectorForm(_userDataFolderText.Text.Trim());
        inspector.ShowDialog(this);
    }

    private static void ApplyDarkGreenTheme(Control parent)
    {
        parent.BackColor = Color.FromArgb(10, 15, 12);
        parent.ForeColor = Color.FromArgb(218, 235, 222);

        foreach (Control control in parent.Controls)
        {
            switch (control)
            {
                case GroupBox:
                    control.BackColor = Color.FromArgb(15, 24, 18);
                    control.ForeColor = Color.FromArgb(113, 220, 145);
                    break;
                case Button button:
                    button.BackColor = Color.FromArgb(24, 55, 35);
                    button.ForeColor = Color.FromArgb(225, 244, 230);
                    button.FlatStyle = FlatStyle.Flat;
                    button.FlatAppearance.BorderColor = Color.FromArgb(48, 150, 83);
                    button.FlatAppearance.MouseOverBackColor = Color.FromArgb(33, 83, 49);
                    break;
                case TextBox textBox:
                    textBox.BackColor = Color.FromArgb(8, 16, 11);
                    textBox.ForeColor = Color.FromArgb(220, 239, 225);
                    break;
                case Label label:
                    label.ForeColor = Color.FromArgb(190, 216, 198);
                    break;
                case Panel:
                    control.BackColor = Color.FromArgb(10, 15, 12);
                    break;
            }

            if (control.HasChildren)
                ApplyDarkGreenTheme(control);
        }
    }

    private static string GetLauncherLogPath()
    {
        string directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AnimTesterLauncher");
        return Path.Combine(directory, "launcher.log");
    }

    private static void WriteLauncherLog(string message, Exception? exception = null)
    {
        try
        {
            string path = GetLauncherLogPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string entry = $"[{DateTimeOffset.Now:O}] {message}";
            if (exception is not null)
            {
                entry += Environment.NewLine + exception;
            }
            File.AppendAllText(path, entry + Environment.NewLine + Environment.NewLine);
        }
        catch
        {
            // Logging must never prevent the game or Launcher from starting.
        }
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
