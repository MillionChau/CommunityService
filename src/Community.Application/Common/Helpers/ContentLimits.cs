namespace Community.Application.Common.Helpers;

/// <summary>
/// Giới hạn độ dài nội dung dùng chung cho validator bài viết.
/// Cột Posts.Content là kiểu "text" (không giới hạn) nên chỉ cần đổi hằng số này.
/// Frontend đồng bộ tại frontend/src/utils/contentLimits.ts.
/// </summary>
public static class ContentLimits
{
    /// <summary>Số ký tự tối đa của nội dung bài viết (gồm cả dòng tiêu đề "# ...").</summary>
    public const int PostContentMaxLength = 50_000;
}
