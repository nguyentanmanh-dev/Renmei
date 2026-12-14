namespace Renmei.Infrastructure.Persistence.Configurations;

public static class PlacementSeedData
{
    public sealed record QuestionSeedItem(int Id, int JlptLevel, string Content);
    public sealed record OptionSeedItem(int Id, int QuestionId, string OptionText, bool IsCorrect);

    public static IReadOnlyList<QuestionSeedItem> Questions { get; } =
    [
        // === Bậc N5 (JlptLevel = 5): Câu 1..5 ===
        new(1, 5, "Cách đọc đúng của từ 「先生」 (giáo viên) là gì?"),
        new(2, 5, "Chữ Kanji 「休む」 có nghĩa tiếng Việt là gì?"),
        new(3, 5, "Cách đọc đúng của từ 「新しい」 (mới) là gì?"),
        new(4, 5, "Trong câu 「毎日みずを＿＿。」 (Mỗi ngày uống nước), động từ phù hợp là chữ nào?"),
        new(5, 5, "Âm Hán Việt và nghĩa đúng của từ 「時間」 là gì?"),

        // === Bậc N4 (JlptLevel = 4): Câu 6..10 ===
        new(6, 4, "Cách đọc đúng của từ 「経験」 (kinh nghiệm) là gì?"),
        new(7, 4, "Từ 「特別」 (ĐẶC BIỆT) được đọc là gì?"),
        new(8, 4, "Chữ Kanji 「説明する」 có nghĩa tiếng Việt là gì?"),
        new(9, 4, "Cách đọc đúng của từ 「都合」 (sự thuận tiện, hoàn cảnh) là gì?"),
        new(10, 4, "Trong câu 「電車に＿＿ように急ぎます。」 (Tôi vội để kịp chuyến tàu), cụm từ phù hợp là gì?"),

        // === Bậc N3 (JlptLevel = 3): Câu 11..15 ===
        new(11, 3, "Cách đọc đúng của từ 「影響」 (ẢNH HƯỞNG) là gì?"),
        new(12, 3, "Từ 「確認する」 có nghĩa tiếng Việt là gì?"),
        new(13, 3, "Cách đọc đúng của từ 「状況」 (TÌNH HUỐNG, tình trạng) là gì?"),
        new(14, 3, "Từ nào dưới đây mang nghĩa 「giải quyết」 (GIẢI QUYẾT) một vấn đề?"),
        new(15, 3, "Cách đọc đúng của từ 「責任」 (TRÁCH NHIỆM) là gì?"),

        // === Bậc N2 (JlptLevel = 2): Câu 16..20 ===
        new(16, 2, "Cách đọc đúng của từ 「妥協」 (THỎA HIỆP) là gì?"),
        new(17, 2, "Từ 「把握する」 (BÁ ÁC) có nghĩa tiếng Việt là gì?"),
        new(18, 2, "Cách đọc đúng của từ 「矛盾」 (MÂU THUẪN) là gì?"),
        new(19, 2, "Từ nào đọc là 「けんきょ」 và mang nghĩa 「khiêm tốn」 (KHIÊM KHƯ)?"),
        new(20, 2, "Cách đọc đúng của từ 「頻繁」 (TẦN PHIỀN — thường xuyên, liên tục) là gì?"),

        // === Bậc N1 (JlptLevel = 1): Câu 21..25 ===
        new(21, 1, "Cách đọc đúng của từ 「曖昧」 (ÁI MUỘI — mơ hồ, không rõ ràng) là gì?"),
        new(22, 1, "Từ 「網羅する」 (VÕNG LA) mang nghĩa tiếng Việt nào sau đây?"),
        new(23, 1, "Cách đọc đúng của từ 「迅速」 (TẤN TỐC — nhanh chóng, khẩn trương) là gì?"),
        new(24, 1, "Từ nào đọc là 「けねん」 và mang nghĩa 「mối lo ngại, e ngại」 (KHẾ NIỆM)?"),
        new(25, 1, "Cách đọc đúng của từ 「顕著」 (HIỂN TRỨ — rõ rệt, nổi bật) là gì?")
    ];

    public static IReadOnlyList<OptionSeedItem> Options { get; } =
    [
        // Câu 1 (N5) -> Đáp án 2
        new(1, 1, "がくせい", false),
        new(2, 1, "せんせい", true),
        new(3, 1, "せんげつ", false),
        new(4, 1, "らいねん", false),

        // Câu 2 (N5) -> Đáp án 7
        new(5, 2, "Đọc sách", false),
        new(6, 2, "Đi bộ", false),
        new(7, 2, "Nghỉ ngơi", true),
        new(8, 2, "Mua sắm", false),

        // Câu 3 (N5) -> Đáp án 9
        new(9, 3, "あたらしい", true),
        new(10, 3, "ふるい", false),
        new(11, 3, "たかい", false),
        new(12, 3, "やすい", false),

        // Câu 4 (N5) -> Đáp án 16
        new(13, 4, "見ます", false),
        new(14, 4, "聞きます", false),
        new(15, 4, "書きます", false),
        new(16, 4, "飲みます", true),

        // Câu 5 (N5) -> Đáp án 18
        new(17, 5, "KHÔNG GIAN — khoảng không", false),
        new(18, 5, "THỜI GIAN — thời gian, giờ giấc", true),
        new(19, 5, "THỜI TIẾT — khí hậu", false),
        new(20, 5, "ĐỊA ĐIỂM — nơi chốn", false),

        // Câu 6 (N4) -> Đáp án 23
        new(21, 6, "けいざい", false),
        new(22, 6, "しけん", false),
        new(23, 6, "けいけん", true),
        new(24, 6, "けんきゅう", false),

        // Câu 7 (N4) -> Đáp án 25
        new(25, 7, "とくべつ", true),
        new(26, 7, "とっきゅう", false),
        new(27, 7, "べつべつ", false),
        new(28, 7, "とくちょう", false),

        // Câu 8 (N4) -> Đáp án 32
        new(29, 8, "Chuẩn bị trước", false),
        new(30, 8, "Luyện tập lại", false),
        new(31, 8, "Chú ý quan sát", false),
        new(32, 8, "Giải thích, thuyết minh", true),

        // Câu 9 (N4) -> Đáp án 34
        new(33, 9, "とかい", false),
        new(34, 9, "つごう", true),
        new(35, 9, "としょ", false),
        new(36, 9, "しゅうごう", false),

        // Câu 10 (N4) -> Đáp án 39
        new(37, 10, "乗り換える", false),
        new(38, 10, "思い出す", false),
        new(39, 10, "間に合う", true),
        new(40, 10, "気をつける", false),

        // Câu 11 (N3) -> Đáp án 41
        new(41, 11, "えいきょう", true),
        new(42, 11, "けいこう", false),
        new(43, 11, "いんしょう", false),
        new(44, 11, "はんきょう", false),

        // Câu 12 (N3) -> Đáp án 48
        new(45, 12, "Mở rộng quy mô", false),
        new(46, 12, "Từ chối đề nghị", false),
        new(47, 12, "So sánh kết quả", false),
        new(48, 12, "Xác nhận, kiểm tra lại", true),

        // Câu 13 (N3) -> Đáp án 50
        new(49, 13, "じょうけん", false),
        new(50, 13, "じょうきょう", true),
        new(51, 13, "じょうたい", false),
        new(52, 13, "かんきょう", false),

        // Câu 14 (N3) -> Đáp án 55
        new(53, 14, "解釈", false),
        new(54, 14, "解説", false),
        new(55, 14, "解決", true),
        new(56, 14, "解散", false),

        // Câu 15 (N3) -> Đáp án 57
        new(57, 15, "せきにん", true),
        new(58, 15, "しんにん", false),
        new(59, 15, "やくわり", false),
        new(60, 15, "ぎむ", false),

        // Câu 16 (N2) -> Đáp án 64
        new(61, 16, "きょうちょう", false),
        new(62, 16, "だとう", false),
        new(63, 16, "きょうりょく", false),
        new(64, 16, "だきょう", true),

        // Câu 17 (N2) -> Đáp án 66
        new(65, 17, "Phê bình gay gắt", false),
        new(66, 17, "Nắm bắt, hiểu rõ tình hình", true),
        new(67, 17, "Trì hoãn kế hoạch", false),
        new(68, 17, "Phát hành tài liệu", false),

        // Câu 18 (N2) -> Đáp án 71
        new(69, 18, "よじゅん", false),
        new(70, 18, "ぼうじゅん", false),
        new(71, 18, "むじゅん", true),
        new(72, 18, "むとん", false),

        // Câu 19 (N2) -> Đáp án 73
        new(73, 19, "謙虚", true),
        new(74, 19, "慎重", false),
        new(75, 19, "誠実", false),
        new(76, 19, "素直", false),

        // Câu 20 (N2) -> Đáp án 80
        new(77, 20, "びんしょう", false),
        new(78, 20, "はんざつ", false),
        new(79, 20, "きんきゅう", false),
        new(80, 20, "ひんぱん", true),

        // Câu 21 (N1) -> Đáp án 82
        new(81, 21, "あんまい", false),
        new(82, 21, "あいまい", true),
        new(83, 21, "きみょう", false),
        new(84, 21, "びみょう", false),

        // Câu 22 (N1) -> Đáp án 87
        new(85, 22, "Loại trừ hoàn toàn", false),
        new(86, 22, "Ngụy tạo bằng chứng", false),
        new(87, 22, "Bao quát, thu thập đầy đủ mọi khía cạnh", true),
        new(88, 22, "Phân tán nguồn lực", false),

        // Câu 23 (N1) -> Đáp án 89
        new(89, 23, "じんそく", true),
        new(90, 23, "しんそく", false),
        new(91, 23, "びんそく", false),
        new(92, 23, "きゅうそく", false),

        // Câu 24 (N1) -> Đáp án 96
        new(93, 24, "憤慨", false),
        new(94, 24, "模索", false),
        new(95, 24, "錯覚", false),
        new(96, 24, "懸念", true),

        // Câu 25 (N1) -> Đáp án 98
        new(97, 25, "けんちょく", false),
        new(98, 25, "けんちょ", true),
        new(99, 25, "げんちょ", false),
        new(100, 25, "かんちょ", false)
    ];

    public static object[] GetQuestionSeedRows()
        => Questions
            .Select(q => (object)new
            {
                q.Id,
                KanjiId = (int?)null,
                q.Content,
                q.JlptLevel,
                IsActive = true
            })
            .ToArray();

    public static object[] GetOptionSeedRows()
        => Options
            .Select(o => (object)new
            {
                o.Id,
                o.QuestionId,
                o.OptionText,
                o.IsCorrect
            })
            .ToArray();

    public static object?[,] GetQuestionInsertValues()
    {
        var matrix = new object?[Questions.Count, 5];
        for (var i = 0; i < Questions.Count; i++)
        {
            var q = Questions[i];
            matrix[i, 0] = q.Id;
            matrix[i, 1] = q.Content;
            matrix[i, 2] = true;
            matrix[i, 3] = q.JlptLevel;
            matrix[i, 4] = null;
        }

        return matrix;
    }

    public static object?[,] GetOptionInsertValues()
    {
        var matrix = new object?[Options.Count, 4];
        for (var i = 0; i < Options.Count; i++)
        {
            var o = Options[i];
            matrix[i, 0] = o.Id;
            matrix[i, 1] = o.IsCorrect;
            matrix[i, 2] = o.OptionText;
            matrix[i, 3] = o.QuestionId;
        }

        return matrix;
    }
}
