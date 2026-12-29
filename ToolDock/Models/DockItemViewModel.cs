using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace ToolDock.Models;

public sealed class DockItemViewModel : INotifyPropertyChanged
{
    // Shared because the hover effect raises these for every icon on every frame.
    private static readonly PropertyChangedEventArgs ScaleChanged = new(nameof(Scale));
    private static readonly PropertyChangedEventArgs OffsetXChanged = new(nameof(OffsetX));
    private static readonly PropertyChangedEventArgs OffsetYChanged = new(nameof(OffsetY));

    private double _scale = 1.0;
    private double _offsetX;
    private double _offsetY;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Path { get; }

    public string Name { get; }

    public ImageSource? Icon { get; }

    /// <summary>Path to a custom icon chosen by the user (optional).</summary>
    public string? IconPath { get; }

    /// <summary>AppUserModelID for UWP/Store apps.</summary>
    public string? AppUserModelId { get; }

    public bool IsUwp { get; }

    public double Scale
    {
        get => _scale;
        set
        {
            // Exact comparison: the icon must come back to exactly 1 to be drawn at rest again.
            if (_scale == value)
            {
                return;
            }

            _scale = value;
            PropertyChanged?.Invoke(this, ScaleChanged);
        }
    }

    public double OffsetX
    {
        get => _offsetX;
        set
        {
            if (Math.Abs(_offsetX - value) < 0.001)
            {
                return;
            }

            _offsetX = value;
            PropertyChanged?.Invoke(this, OffsetXChanged);
        }
    }

    public double OffsetY
    {
        get => _offsetY;
        set
        {
            if (Math.Abs(_offsetY - value) < 0.001)
            {
                return;
            }

            _offsetY = value;
            PropertyChanged?.Invoke(this, OffsetYChanged);
        }
    }

    public DockItemViewModel(
        string path,
        string name,
        ImageSource? icon,
        string? iconPath = null,
        string? appUserModelId = null,
        bool isUwp = false)
    {
        Path = path;
        Name = name;
        Icon = icon;
        IconPath = iconPath;
        AppUserModelId = appUserModelId;
        IsUwp = isUwp;
    }

    public DockItemConfig ToConfig()
    {
        return new DockItemConfig
        {
            Path = Path,
            Name = Name,
            IconPath = IconPath,
            AppUserModelId = AppUserModelId,
            IsUwp = IsUwp
        };
    }
}
