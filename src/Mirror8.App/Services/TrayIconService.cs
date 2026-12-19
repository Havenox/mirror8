using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Mirror8.Core.Models;

namespace Mirror8.App.Services;

/// <summary>
/// Ícone residente na Área de Notificação do Windows com menu contextual e ícone Eco com indicador de estado.
/// </summary>
internal sealed partial class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _pauseItem;
    private Icon? _currentIcon;
    private readonly Icon _ecoIcon;
    private EngineState _lastIconState = (EngineState)(-1);
    private bool _disposed;

    public TrayIconService()
    {
        using var stream = System.Windows.Application.GetResourceStream(new Uri("/Mirror8.App;component/Assets/mirror8.ico", UriKind.Relative)).Stream;
        _ecoIcon = new Icon(stream, 32, 32);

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
            Icon next = CreateStatusIcon(status.State);
            _notifyIcon.Icon = next;
            _currentIcon?.Dispose();
            _currentIcon = next;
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
        _currentIcon?.Dispose();
        _ecoIcon.Dispose();
    }

    private Icon CreateStatusIcon(EngineState state)
    {
        Color indicator = state switch
        {
            EngineState.Mirroring => Color.FromArgb(100, 220, 184),
            EngineState.Paused => Color.FromArgb(251, 191, 36),
            EngineState.Error => Color.FromArgb(239, 68, 68),
            _ => Color.FromArgb(179, 179, 179),
        };

        using Bitmap bitmap = _ecoIcon.ToBitmap();
        using Graphics graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using SolidBrush brush = new(indicator);
        graphics.FillEllipse(Brushes.Black, 20, 20, 12, 12);
        graphics.FillEllipse(brush, 22, 22, 8, 8);

        nint handle = bitmap.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(handle).Clone();
        }
        finally
        {
            _ = DestroyIcon(handle);
        }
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
        public override Color MenuItemBorder => Color.FromArgb(100, 100, 220, 184);
        public override Color MenuBorder => Color.FromArgb(50, 255, 255, 255);
        public override Color ToolStripDropDownBackground => Color.FromArgb(24, 24, 24);
        public override Color ImageMarginGradientBegin => Color.FromArgb(24, 24, 24);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(24, 24, 24);
        public override Color ImageMarginGradientEnd => Color.FromArgb(24, 24, 24);
        public override Color SeparatorDark => Color.FromArgb(42, 255, 255, 255);
        public override Color SeparatorLight => Color.Transparent;
    }
}
