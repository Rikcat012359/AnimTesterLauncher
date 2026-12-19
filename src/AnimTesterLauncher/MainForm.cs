using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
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
    private readonly TextBox _gameFolderText = new();
    private readonly TextBox _userDataFolderText = new();
    private readonly Label _statusLabel = new();
    private readonly Label _gameProcessLabel = new();
    private readonly Button _installButton = new();
    private readonly Button _launchButton = new();
    private readonly Button _focusGameButton = new();
    private readonly Button _viewDataButton = new();
    private readonly Button _importLuaButton = new();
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
        StyleMainActions();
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
            RowCount = 6,
            Padding = new Padding(20),
            BackColor = BackColor
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 82));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 82));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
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

        _statusLabel.Dock = DockStyle.Fill;
        _statusLabel.AutoSize = false;
        _statusLabel.Padding = new Padding(12);
        _statusLabel.BackColor = Color.White;
        _statusLabel.ForeColor = Color.FromArgb(55, 64, 78);
        _statusLabel.BorderStyle = BorderStyle.FixedSingle;
        _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        root.Controls.Add(_statusLabel, 0, 4);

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
        root.Controls.Add(actions, 0, 5);

        Controls.Add(root);
    }

    private void StyleMainActions()
    {
        _viewDataButton.BackColor = Color.FromArgb(28, 91, 52);
        _viewDataButton.ForeColor = Color.FromArgb(235, 255, 240);
        _viewDataButton.FlatStyle = FlatStyle.Flat;
        _viewDataButton.FlatAppearance.BorderSize = 1;
        _viewDataButton.FlatAppearance.BorderColor = Color.FromArgb(83, 194, 119);
        _viewDataButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(38, 112, 66);

        _importLuaButton.BackColor = Color.FromArgb(24, 55, 35);
        _importLuaButton.ForeColor = Color.FromArgb(225, 244, 230);
        _importLuaButton.FlatStyle = FlatStyle.Flat;
        _importLuaButton.FlatAppearance.BorderSize = 1;
        _importLuaButton.FlatAppearance.BorderColor = Color.FromArgb(48, 150, 83);
        _importLuaButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(33, 83, 49);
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
        _gameProcessLabel.Location = new Point(12, 27);
        _gameProcessLabel.Size = new Size(320, 25);
        _gameProcessLabel.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
        _gameProcessLabel.ForeColor = Color.FromArgb(55, 64, 78);
        _gameProcessLabel.TextAlign = ContentAlignment.MiddleLeft;

        _focusGameButton.Text = "Focar jogo";
        _focusGameButton.Size = new Size(105, 32);
        _focusGameButton.Location = new Point(0, 22);
        _focusGameButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _focusGameButton.Enabled = false;
        _focusGameButton.Click += (_, _) => FocusGame();

        _viewDataButton.Text = "Visualizar dados";
        _viewDataButton.Size = new Size(165, 32);
        _viewDataButton.Location = new Point(0, 22);
        _viewDataButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _viewDataButton.Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold);
        _viewDataButton.Click += (_, _) => OpenMemoryInspector();

        _importLuaButton.Text = "Importar código Lua";
        _importLuaButton.Size = new Size(165, 32);
        _importLuaButton.Location = new Point(0, 22);
        _importLuaButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _importLuaButton.Click += (_, _) => ImportLuaCode();

        group.Controls.Add(_gameProcessLabel);
        group.Controls.Add(_focusGameButton);
        group.Controls.Add(_viewDataButton);
        group.Controls.Add(_importLuaButton);

        group.Resize += (_, _) =>
        {
            int right = group.ClientSize.Width - 12;
            _focusGameButton.Left = right - _focusGameButton.Width;
            _viewDataButton.Left = _focusGameButton.Left - _viewDataButton.Width - 8;
            _importLuaButton.Left = _viewDataButton.Left - _importLuaButton.Width - 8;
            _gameProcessLabel.Width = Math.Max(140, _importLuaButton.Left - _gameProcessLabel.Left - 18);
        };

        int initialRight = group.ClientSize.Width - 12;
        _focusGameButton.Left = initialRight - _focusGameButton.Width;
        _viewDataButton.Left = _focusGameButton.Left - _viewDataButton.Width - 8;
        _importLuaButton.Left = _viewDataButton.Left - _importLuaButton.Width - 8;
        _gameProcessLabel.Width = Math.Max(140, _importLuaButton.Left - _gameProcessLabel.Left - 18);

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
        bool importedLuaInstalled = !string.IsNullOrWhiteSpace(userDataFolder)
            && File.Exists(Path.Combine(userDataFolder, "mods", "launcher-imported-test", "main.lua"));

        _launchButton.Enabled = exe is not null && nativeDataPath;
        _installButton.Enabled = nativeDataPath && exe is not null;
        _importLuaButton.Enabled = nativeDataPath;

        var lines = new List<string>
        {
            exe is null ? "Jogo: selecione a pasta que contém sm64coopdx.exe." : $"Jogo: executável encontrado ({Path.GetFileName(exe)}).",
            nativeDataPath ? $"AppData: selecionado corretamente ({userDataFolder})." : $"AppData: selecione a pasta detectada pelo jogo ({expected}).",
            animTesterInstalled ? "Anim-Tester: revisão aprovada do GitHub instalada." : "Anim-Tester: ausente ou diferente da revisão aprovada.",
            speedometerInstalled ? "Speedometer: revisão aprovada do GitHub instalada." : "Speedometer: ausente ou diferente da revisão aprovada.",
            memoryBridgeInstalled ? "CoopDX Memory Bridge: telemetria pronta para o inspetor." : "CoopDX Memory Bridge: será instalado pelo botão de atualização.",
            importedLuaInstalled ? "Código Lua de teste: instalado em mods/launcher-imported-test." : "Código Lua de teste: nenhum script importado."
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

    private void ImportLuaCode()
    {
        string userDataFolder = _userDataFolderText.Text.Trim();
        if (!Sm64CoopDxPaths.IsNativeUserDataFolder(userDataFolder, out string expectedFolder))
        {
            MessageBox.Show(this,
                "Selecione a pasta de dados que o SM64CoopDX realmente utiliza:\r\n" + expectedFolder,
                "Pasta AppData incompatível", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var editor = new LuaCodeImportDialog();
        if (editor.ShowDialog(this) != DialogResult.OK)
            return;

        string source = editor.Code;
        if (string.IsNullOrWhiteSpace(source))
        {
            MessageBox.Show(this, "Cole ou abra um script Lua antes de continuar.",
                "Código vazio", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (source.IndexOf('\0') >= 0)
        {
            MessageBox.Show(this, "O script contém caracteres nulos e não pode ser instalado.",
                "Arquivo inválido", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        byte[] sourceBytes = Encoding.UTF8.GetBytes(source);
        if (sourceBytes.Length > LuaCodeImportDialog.MaximumCodeBytes)
        {
            MessageBox.Show(this,
                "O script excede o limite de 256 KB. Divida o código em arquivos menores ou remova conteúdo desnecessário.",
                "Script muito grande", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        const string safetyWarning =
            "Você está prestes a instalar um script Lua no carregador normal de mods do SM64CoopDX.\r\n\r\n" +
            "Scripts podem alterar o comportamento do jogo, causar travamentos ou afetar uma partida. " +
            "O Launcher NÃO audita o código, não garante que ele seja seguro e não verifica se a lógica está correta.\r\n\r\n" +
            "Use apenas código próprio ou revisado por uma fonte confiável. Faça o primeiro teste em uma partida local/offline. " +
            "Não use scripts desconhecidos para interferir em partidas públicas, permissões ou votações.\r\n\r\n" +
            "O arquivo será instalado como um mod separado. O jogo precisa carregá-lo por Mods & Gamemodes; " +
            "esta versão do Launcher não injeta nem executa Lua instantaneamente em uma partida já aberta.\r\n\r\n" +
            "Deseja continuar?";
        if (MessageBox.Show(this, safetyWarning, "Aviso: código Lua externo",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;

        string modsRoot = Path.GetFullPath(Path.Combine(userDataFolder, "mods"));
        string destinationDirectory = Path.GetFullPath(Path.Combine(modsRoot, "launcher-imported-test"));
        string relativeDestination = Path.GetRelativePath(modsRoot, destinationDirectory);
        if (Path.IsPathRooted(relativeDestination)
            || relativeDestination == ".."
            || relativeDestination.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            MessageBox.Show(this, "O destino do mod não passou na validação de caminho.",
                "Destino inválido", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        string destinationPath = Path.Combine(destinationDirectory, "main.lua");
        string backupPath = string.Empty;
        try
        {
            Directory.CreateDirectory(destinationDirectory);

            if (File.Exists(destinationPath))
            {
                DialogResult overwrite = MessageBox.Show(this,
                    "Já existe um script importado anteriormente. Deseja substituí-lo?\r\n\r\n" +
                    "A versão atual será guardada em uma pasta de backup do Launcher.",
                    "Substituir script importado", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2);
                if (overwrite != DialogResult.Yes)
                    return;

                string backupDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "AnimTesterLauncher", "backups");
                Directory.CreateDirectory(backupDirectory);
                backupPath = Path.Combine(backupDirectory,
                    "launcher-imported-test-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".lua");
                File.Copy(destinationPath, backupPath, overwrite: false);
            }

            string installedSource = EnsureLuaModMetadata(source);
            string temporaryPath = destinationPath + ".tmp";
            try
            {
                File.WriteAllText(temporaryPath, installedSource, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                File.Move(temporaryPath, destinationPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }

            string modName = GetLuaModDisplayName(installedSource);
            GameProcessMonitor.GetStatusText(out bool gameIsRunning);
            string message =
                "Script instalado com sucesso.\r\n\r\n" +
                "Mod: " + modName + "\r\n" +
                "Destino: " + destinationPath + "\r\n";
            if (!string.IsNullOrWhiteSpace(backupPath))
                message += "Backup anterior: " + backupPath + "\r\n";

            if (gameIsRunning)
            {
                message += "\r\nO SM64CoopDX já está aberto. Feche e reabra o jogo para carregar a versão importada. " +
                    "Depois, habilite o mod em Mods & Gamemodes.";
            }
            else
            {
                message += "\r\nAbra o SM64CoopDX e habilite o mod em Mods & Gamemodes para carregá-lo.";
            }

            _statusLabel.Text = "Script Lua de teste instalado: " + modName +
                ". O carregamento é feito pelo menu Mods & Gamemodes.";
            MessageBox.Show(this, message, "Script Lua instalado",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshStatus();
            RefreshGameProcessStatus();
        }
        catch (Exception ex)
        {
            WriteLauncherLog("Could not install imported Lua test mod.", ex);
            MessageBox.Show(this,
                "Não foi possível instalar o script.\r\n" + ex.Message +
                (string.IsNullOrWhiteSpace(backupPath) ? "" : "\r\nBackup salvo em: " + backupPath),
                "Falha ao importar Lua", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string EnsureLuaModMetadata(string source)
    {
        string[] lines = source.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        bool hasName = lines.Take(40).Any(line =>
            line.TrimStart().StartsWith("-- name:", StringComparison.OrdinalIgnoreCase));
        if (hasName)
            return source;

        return "-- name: Launcher Imported Test\r\n" +
            "-- description: Script Lua importado pelo SM64CoopDX Controller para testes.\r\n\r\n" +
            source;
    }

    private static string GetLuaModDisplayName(string source)
    {
        foreach (string line in source.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Take(40))
        {
            string trimmed = line.TrimStart();
            if (trimmed.StartsWith("-- name:", StringComparison.OrdinalIgnoreCase))
            {
                int separator = trimmed.IndexOf(':');
                string name = trimmed[(separator + 1)..].Trim();
                if (!string.IsNullOrWhiteSpace(name))
                    return name;
            }
        }

        return "Launcher Imported Test";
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

internal sealed class LuaCodeImportDialog : Form
{
    public const int MaximumCodeBytes = 256 * 1024;

    private readonly RichTextBox _editor = new();

    public string Code => _editor.Text;

    public LuaCodeImportDialog()
    {
        Text = "Importar código Lua para teste";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(700, 480);
        Size = new Size(860, 650);
        BackColor = Color.FromArgb(10, 15, 12);
        ForeColor = Color.FromArgb(220, 239, 225);
        Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(16),
            BackColor = BackColor
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 78));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));

        var heading = new Label
        {
            Dock = DockStyle.Fill,
            Text =
                "Cole um script Lua ou abra um arquivo .lua.\r\n" +
                "O código será instalado como um mod separado; o Launcher não executa nem valida o script diretamente.",
            ForeColor = Color.FromArgb(190, 216, 198),
            TextAlign = ContentAlignment.MiddleLeft
        };
        root.Controls.Add(heading, 0, 0);

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = BackColor,
            Padding = new Padding(0, 3, 0, 0)
        };

        var openButton = CreateToolButton("Abrir arquivo .lua");
        openButton.Click += (_, _) => OpenLuaFile();
        var pasteButton = CreateToolButton("Colar");
        pasteButton.Click += (_, _) => PasteFromClipboard();
        var clearButton = CreateToolButton("Limpar");
        clearButton.Click += (_, _) => _editor.Clear();

        toolbar.Controls.Add(openButton);
        toolbar.Controls.Add(pasteButton);
        toolbar.Controls.Add(clearButton);
        root.Controls.Add(toolbar, 0, 1);

        _editor.Dock = DockStyle.Fill;
        _editor.AcceptsTab = true;
        _editor.WordWrap = false;
        _editor.ScrollBars = RichTextBoxScrollBars.Both;
        _editor.Font = new Font("Consolas", 10F, FontStyle.Regular, GraphicsUnit.Point);
        _editor.BackColor = Color.FromArgb(5, 13, 8);
        _editor.ForeColor = Color.FromArgb(205, 239, 215);
        _editor.BorderStyle = BorderStyle.FixedSingle;
        _editor.DetectUrls = false;
        root.Controls.Add(_editor, 0, 2);

        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(0, 8, 0, 0),
            BackColor = BackColor
        };

        var continueButton = CreateToolButton("Continuar");
        continueButton.Width = 112;
        continueButton.DialogResult = DialogResult.OK;
        var cancelButton = CreateToolButton("Cancelar");
        cancelButton.Width = 100;
        cancelButton.DialogResult = DialogResult.Cancel;

        footer.Controls.Add(continueButton);
        footer.Controls.Add(cancelButton);
        root.Controls.Add(footer, 0, 3);

        Controls.Add(root);
        AcceptButton = continueButton;
        CancelButton = cancelButton;
    }

    private static Button CreateToolButton(string text)
    {
        return new Button
        {
            Text = text,
            AutoSize = false,
            Width = 145,
            Height = 30,
            Margin = new Padding(0, 0, 8, 0),
            BackColor = Color.FromArgb(24, 55, 35),
            ForeColor = Color.FromArgb(225, 244, 230),
            FlatStyle = FlatStyle.Flat,
            UseVisualStyleBackColor = false
        }.WithFlatAppearance();
    }

    private void OpenLuaFile()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Selecionar script Lua",
            Filter = "Scripts Lua (*.lua)|*.lua",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            var info = new FileInfo(dialog.FileName);
            if (info.Length > MaximumCodeBytes)
            {
                MessageBox.Show(this, "O arquivo excede o limite de 256 KB.",
                    "Arquivo muito grande", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _editor.Text = File.ReadAllText(dialog.FileName, new UTF8Encoding(false, true));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Não foi possível ler o arquivo Lua.\r\n" + ex.Message,
                "Falha ao abrir arquivo", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void PasteFromClipboard()
    {
        try
        {
            if (!Clipboard.ContainsText())
            {
                MessageBox.Show(this, "A área de transferência não contém texto.",
                    "Nada para colar", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _editor.Paste();
            _editor.Focus();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Não foi possível colar o código.\r\n" + ex.Message,
                "Falha ao colar", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}

internal static class ButtonAppearanceExtensions
{
    public static Button WithFlatAppearance(this Button button)
    {
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = Color.FromArgb(48, 150, 83);
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(33, 83, 49);
        return button;
    }
}

}
