using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MCModMigrator.Core.Migration;

namespace MCModMigrator.App.Converters;

/// <summary>
/// jar 里的图标字节 → <see cref="ImageSource"/>。
/// 图标全部来自内存字节，不用 pack://siteoforigin（单文件发布下那个会失效）。
/// </summary>
public sealed class ByteArrayToImageSourceConverter : IValueConverter
{
    private byte[]? _cachedBytes;
    private ImageSource? _cachedImage;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not byte[] bytes || bytes.Length == 0)
        {
            return null;
        }

        if (ReferenceEquals(bytes, _cachedBytes) && _cachedImage is not null)
        {
            return _cachedImage;
        }

        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.DecodePixelWidth = 64;
            bitmap.EndInit();
            bitmap.Freeze();

            _cachedBytes = bytes;
            _cachedImage = bitmap;
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// 迁移状态 → 不透明度。整体只用黑白灰，靠明暗区分轻重，不引入彩色。
/// 文字本身已经写明状态，所以这里只做视觉分层。
/// </summary>
public sealed class StatusToOpacityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        MigrationStatus.Ready => 1.0,
        MigrationStatus.Failed => 1.0,
        MigrationStatus.AlreadyPresent => 0.8,
        MigrationStatus.NoAdaptation => 0.65,
        MigrationStatus.LoaderMismatch => 0.65,
        MigrationStatus.LocalBuild => 0.65,
        MigrationStatus.UnknownSource => 0.55,
        _ => 1.0,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class InverseBooleanConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool flag && !flag;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool flag && !flag;
}

/// <summary>null → Collapsed，非 null → Visible。</summary>
public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is null ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>空字符串 → Collapsed，非空 → Visible。</summary>
public sealed class EmptyStringToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => string.IsNullOrWhiteSpace(value as string) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
