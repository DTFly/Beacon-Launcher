using System.Text;

namespace Beacon.Core.Utilities;

/// <summary>项目统一使用的文本编码。</summary>
public static class TextEncodings
{
    /// <summary>UTF-8（无 BOM）。所有配置、JSON、启动参数文件都使用它。</summary>
    public static UTF8Encoding Utf8NoBom { get; } = new(encoderShouldEmitUTF8Identifier: false);
}
