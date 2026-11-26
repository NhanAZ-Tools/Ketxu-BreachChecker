namespace KiemTraLoThongTin;

public class PasswordCheckResult
{
	public string PasswordValue { get; set; } = "";

	public int LeakCount { get; set; }

	public string LeakCountFormatted
	{
		get
		{
			if (LeakCount <= 0)
			{
				return "0";
			}
			return LeakCount.ToString("N0");
		}
	}

	public string StatusText
	{
		get
		{
			if (LeakCount <= 0)
			{
				return "✅ AN TOÀN";
			}
			return "\ud83d\udea8 ĐÃ BỊ LỘ";
		}
	}

	public string Recommendation
	{
		get
		{
			if (LeakCount <= 0)
			{
				return "Chưa thấy trong kho lộ, vẫn nên dùng riêng cho từng tài khoản.";
			}
			return "NGỪNG DÙNG NGAY! Đổi mật khẩu mới dài >= 12 ký tự và bật 2FA.";
		}
	}
}
