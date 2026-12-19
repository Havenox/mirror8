using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Mirror8.Core.Models;

namespace Mirror8.App.Services;

/// <summary>
/// Ícone residente na Área de Notificação do Windows com menu contextual e ícone vetorial dinâmico.
/// </summary>
internal sealed partial class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _pauseItem;
    private Icon? _currentIcon;
    private nint _currentHIcon;
    private EngineState _lastIconState = (EngineState)(-1);
    private bool _disposed;

    public TrayIconService()
    {
        ContextMenuStrip menu = new()
        {
            Renderer = new DarkMenuRenderer(),
            ShowImageMargin = false,
            ForeColor = Color.White,
            BackColor = Color.FromArgb(24, 24, 24),
        };

        ToolStripMenuItem openItem = new("Abrir Mirror 8");
        openItem.Click += (_, _) => ToggleFlyoutRequested?.Invoke();

        _pauseItem = new ToolStripMenuItem("Pausar espelhamento");
        _pauseItem.Click += (_, _) => TogglePauseRequested?.Invoke();

        ToolStripMenuItem disableAllItem = new("Desativar todos os espelhos");
        disableAllItem.Click += (_, _) => DisableAllRequested?.Invoke();

        ToolStripMenuItem exitItem = new("Sair")
        {
            ForeColor = Color.FromArgb(239, 68, 68),
        };
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(openItem);
        menu.Items.Add(_pauseItem);
        menu.Items.Add(disableAllItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Text = "Mirror 8 — Em espera",
            ContextMenuStrip = menu,
            Visible = true,
        };

        UpdateState(EngineStatusSnapshot.Stopped);

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                ToggleFlyoutRequested?.Invoke();
            }
        };
    }

    public event Action? ToggleFlyoutRequested;

    public event Action? TogglePauseRequested;

    public event Action? DisableAllRequested;

    public event Action? ExitRequested;

    public void UpdateState(EngineStatusSnapshot status)
    {
        if (_disposed)
        {
            return;
        }

        _pauseItem.Text = status.IsPaused ? "Retomar espelhamento" : "Pausar espelhamento";

        string tip = status.State switch
        {
            EngineState.Mirroring => $"Mirror 8 — Espelhando ({status.ActiveDestinationCount})",
            EngineState.Paused => "Mirror 8 — Pausado",
            EngineState.Error => "Mirror 8 — Atenção no dispositivo",
            _ => "Mirror 8 — Em espera (silêncio)",
        };

        // NotifyIcon.Text tem limite de 63 caracteres no WinForms antigo.
        _notifyIcon.Text = tip.Length > 63 ? tip[..63] : tip;

        if (_lastIconState != status.State)
        {
            _lastIconState = status.State;
            ReplaceIcon(CreateMirror8Icon(status.State));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
        ReleaseIconHandles();
    }

    private void ReplaceIcon((Icon icon, nint hIcon) created)
    {
        Icon? oldIcon = _currentIcon;
        nint oldHIcon = _currentHIcon;

        _currentIcon = created.icon;
        _currentHIcon = created.hIcon;
        _notifyIcon.Icon = _currentIcon;

        oldIcon?.Dispose();
        if (oldHIcon != nint.Zero)
        {
            _ = DestroyIcon(oldHIcon);
        }
    }

    private void ReleaseIconHandles()
    {
        _currentIcon?.Dispose();
        _currentIcon = null;

        if (_currentHIcon != nint.Zero)
        {
            _ = DestroyIcon(_currentHIcon);
            _currentHIcon = nint.Zero;
        }
    }

    private static (Icon icon, nint hIcon) CreateMirror8Icon(EngineState state)
    {
        const int size = 32;
        using Bitmap bitmap = new(size, size);
        using Graphics g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        // Fundo circular ultra-dark glass
        using SolidBrush bgBrush = new(Color.FromArgb(245, 18, 18, 18));
        g.FillEllipse(bgBrush, 1, 1, size - 2, size - 2);

        Color ringColor = state switch
        {
            EngineState.Mirroring => Color.FromArgb(255, 30, 215, 96), // #1ED760
            EngineState.Paused => Color.FromArgb(255, 251, 191, 36),   // #FBBF24
            EngineState.Error => Color.FromArgb(255, 239, 68, 68),     // #EF4444
            _ => Color.FromArgb(220, 179, 179, 179),                   // Idle
        };

        using Pen outerPen = new(Color.FromArgb(90, ringColor), 1.6f);
        g.DrawEllipse(outerPen, 2.2f, 2.2f, size - 4.4f, size - 4.4f);

        // Símbolo "8" estilizado em duplo aro espelhado
        using Pen glyphPen = new(ringColor, 2.6f);
        g.DrawEllipse(glyphPen, 10.5f, 6.5f, 11f, 9.5f);
        g.DrawEllipse(glyphPen, 9.5f, 15.0f, 13f, 10.5f);

        nint hIcon = bitmap.GetHicon();
        Icon icon = (Icon)Icon.FromHandle(hIcon).Clone();
        _ = DestroyIcon(hIcon);
        return (icon, nint.Zero);
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint hIcon);

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer()
            : base(new DarkColorTable())
        {
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.ForeColor == Color.FromArgb(239, 68, 68)
                ? e.Item.ForeColor
                : Color.White;
            base.OnRenderItemText(e);
        }
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color MenuItemSelected => Color.FromArgb(40, 40, 40);
        public override Color MenuItemBorder => Color.FromArgb(64, 30, 215, 96);
        public override Color MenuBorder => Color.FromArgb(50, 255, 255, 255);
        public override Color ToolStripDropDownBackground => Color.FromArgb(24, 24, 24);
        public override Color ImageMarginGradientBegin => Color.FromArgb(24, 24, 24);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(24, 24, 24);
        public override Color ImageMarginGradientEnd => Color.FromArgb(24, 24, 24);
        public override Color SeparatorDark => Color.FromArgb(42, 255, 255, 255);
        public override Color SeparatorLight => Color.Transparent;
    }
}
