using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace KiemTraLoThongTin;

public partial class MainWindow : Window, IComponentConnector
{
	private static readonly HttpClient _httpClient = new HttpClient();

	private BreachRecord? _selectedBreach;

	private List<BreachRecord> _lastEmailResults = new List<BreachRecord>();

	private List<string> _lastScannedEmails = new List<string>();

	private List<PasswordCheckResult> _lastPasswordResults = new List<PasswordCheckResult>();

	private CancellationTokenSource? _emailCts;

	public MainWindow()
	{
		InitializeComponent();
		ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls13;
		_httpClient.Timeout = TimeSpan.FromSeconds(20.0);
		_httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("KetxuTools-BreachChecker/2.1");
	}

	private void BtnLoadEmailFile_Click(object sender, RoutedEventArgs e)
	{
		OpenFileDialog openFileDialog = new OpenFileDialog
		{
			Title = "Chọn file chứa danh sách Email",
			Filter = "File văn bản / CSV (*.txt;*.csv)|*.txt;*.csv|Tất cả (*.*)|*.*"
		};
		if (openFileDialog.ShowDialog() != true)
		{
			return;
		}
		try
		{
			string rawText = File.ReadAllText(openFileDialog.FileName);
			List<string> list = ExtractEmails(rawText);
			if (list.Count == 0)
			{
				MessageBox.Show("Không tìm thấy địa chỉ email hợp lệ nào trong file đã chọn.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Asterisk);
			}
			else
			{
				TxtEmails.Text = string.Join(Environment.NewLine, list);
			}
		}
		catch (Exception ex)
		{
			MessageBox.Show("Không thể đọc file: " + ex.Message, "Lỗi", MessageBoxButton.OK, MessageBoxImage.Hand);
		}
	}

	private void BtnStopEmailScan_Click(object sender, RoutedEventArgs e)
	{
		_emailCts?.Cancel();
		BtnStopEmailScan.IsEnabled = false;
	}

	private async void BtnCheckEmails_Click(object sender, RoutedEventArgs e)
	{
		List<string> emails = ExtractEmails(TxtEmails.Text);
		if (emails.Count == 0)
		{
			MessageBox.Show("Vui lòng nhập ít nhất 1 địa chỉ Email hợp lệ (ví dụ: tenban@gmail.com).", "Thiếu dữ liệu", MessageBoxButton.OK, MessageBoxImage.Exclamation);
			return;
		}
		_emailCts = new CancellationTokenSource();
		CancellationToken token = _emailCts.Token;
		BtnCheckEmails.IsEnabled = false;
		BtnLoadEmailFile.IsEnabled = false;
		BtnStopEmailScan.IsEnabled = true;
		BtnExportEmailTxt.IsEnabled = false;
		BtnExportEmailCsv.IsEnabled = false;
		DgBreaches.ItemsSource = null;
		PanelDetail.Visibility = Visibility.Collapsed;
		_lastEmailResults.Clear();
		_lastScannedEmails = emails;
		PbEmailProgress.Minimum = 0.0;
		PbEmailProgress.Maximum = emails.Count;
		PbEmailProgress.Value = 0.0;
		LblEmailProgress.Text = $"0 / {emails.Count} email";
		SetEmailAlertState("loading", $"⏳ ĐANG QUÉT {emails.Count} EMAIL...", "Đang đối chiếu trực tiếp trên hệ thống XposedOrNot và LeakCheck...");
		int doneCount = 0;
		bool cancelled = false;
		try
		{
			foreach (string item in emails)
			{
				token.ThrowIfCancellationRequested();
				LblEmailAlertSub.Text = "Đang kiểm tra: " + item + "...";
				List<BreachRecord> collection = await ScanSingleEmailAsync(item, token);
				_lastEmailResults.AddRange(collection);
				doneCount++;
				PbEmailProgress.Value = doneCount;
				LblEmailProgress.Text = $"{doneCount} / {emails.Count} email";
				if (doneCount < emails.Count)
				{
					await Task.Delay(180, token);
				}
			}
		}
		catch (OperationCanceledException)
		{
			cancelled = true;
		}
		catch (Exception ex2)
		{
			SetEmailAlertState("warning", "⚠\ufe0f LỖI TRONG QUÁ TRÌNH QUÉT", ex2.Message);
		}
		finally
		{
			_emailCts?.Dispose();
			_emailCts = null;
			BtnCheckEmails.IsEnabled = true;
			BtnLoadEmailFile.IsEnabled = true;
			BtnStopEmailScan.IsEnabled = false;
		}
		if (cancelled)
		{
			SetEmailAlertState("warning", $"⏹ ĐÃ DỪNG QUÉT ({doneCount}/{emails.Count} EMAIL)", $"Đã phát hiện {_lastEmailResults.Count} vụ rò rỉ trước khi dừng. Bạn vẫn có thể xem hoặc xuất log các kết quả đã quét.");
		}
		else if (_lastEmailResults.Count == 0)
		{
			SetEmailAlertState("safe", $"✅ AN TOÀN: CHƯA PHÁT HIỆN RÒ RỈ ({doneCount} EMAIL ĐÃ QUÉT)", "Không email nào trong danh sách xuất hiện trong các vụ rò rỉ công khai của XposedOrNot và LeakCheck.");
		}
		else
		{
			int num = _lastEmailResults.Select((BreachRecord x) => x.TargetEmail).Distinct().Count();
			SetEmailAlertState("danger", $"\ud83d\udea8 NGUY HIỂM! PHÁT HIỆN {_lastEmailResults.Count} VỤ RÒ RỈ TRÊN {num}/{doneCount} EMAIL!", "Bấm vào từng dòng trong bảng bên dưới để xem thời điểm lộ, loại dữ liệu bị đánh cắp và hướng dẫn khắc phục ngay.");
		}
		if (_lastEmailResults.Count > 0)
		{
			DgBreaches.ItemsSource = _lastEmailResults;
			DgBreaches.SelectedIndex = 0;
			BtnExportEmailTxt.IsEnabled = true;
			BtnExportEmailCsv.IsEnabled = true;
		}
	}

	private async Task<List<BreachRecord>> ScanSingleEmailAsync(string email, CancellationToken token)
	{
		Task<List<BreachRecord>> taskXon = CheckXposedOrNotAnalyticsAsync(email, token);
		Task<List<BreachRecord>> taskLeakCheck = CheckLeakCheckAsync(email, token);
		await Task.WhenAll<List<BreachRecord>>(taskXon, taskLeakCheck);
		List<BreachRecord> list = new List<BreachRecord>();
		list.AddRange(taskXon.Result);
		foreach (BreachRecord lc in taskLeakCheck.Result)
		{
			BreachRecord breachRecord = list.FirstOrDefault((BreachRecord x) => x.BreachName.Equals(lc.BreachName, StringComparison.OrdinalIgnoreCase) || (!string.IsNullOrEmpty(x.Domain) && x.Domain.Equals(lc.BreachName, StringComparison.OrdinalIgnoreCase)));
			if (breachRecord != null)
			{
				breachRecord.ApiSource += " + LeakCheck";
				if (breachRecord.BreachDate == "Không rõ" && lc.BreachDate != "Không rõ")
				{
					breachRecord.BreachDate = lc.BreachDate;
				}
			}
			else
			{
				list.Add(lc);
			}
		}
		return list.OrderByDescending((BreachRecord x) => x.BreachDate).ToList();
	}

	private List<string> ExtractEmails(string rawText)
	{
		if (string.IsNullOrWhiteSpace(rawText))
		{
			return new List<string>();
		}
		return (from t in rawText.Split(new char[6] { '\r', '\n', ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
			select t.Trim().ToLower()).Where(IsValidEmail).Distinct().ToList();
	}

	private void SetEmailAlertState(string state, string title, string subtitle)
	{
		LblEmailAlertTitle.Text = title;
		LblEmailAlertSub.Text = subtitle;
		switch (state)
		{
		case "danger":
			BorderEmailAlert.Background = new SolidColorBrush(Color.FromRgb(69, 10, 10));
			BorderEmailAlert.BorderBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68));
			LblEmailAlertTitle.Foreground = new SolidColorBrush(Color.FromRgb(254, 202, 202));
			LblEmailAlertSub.Foreground = new SolidColorBrush(Color.FromRgb(252, 165, 165));
			break;
		case "safe":
			BorderEmailAlert.Background = new SolidColorBrush(Color.FromRgb(6, 78, 59));
			BorderEmailAlert.BorderBrush = new SolidColorBrush(Color.FromRgb(16, 185, 129));
			LblEmailAlertTitle.Foreground = new SolidColorBrush(Color.FromRgb(167, 243, 208));
			LblEmailAlertSub.Foreground = new SolidColorBrush(Color.FromRgb(209, 250, 229));
			break;
		case "warning":
			BorderEmailAlert.Background = new SolidColorBrush(Color.FromRgb(69, 26, 3));
			BorderEmailAlert.BorderBrush = new SolidColorBrush(Color.FromRgb(245, 158, 11));
			LblEmailAlertTitle.Foreground = new SolidColorBrush(Color.FromRgb(253, 230, 138));
			LblEmailAlertSub.Foreground = new SolidColorBrush(Color.FromRgb(254, 243, 199));
			break;
		default:
			BorderEmailAlert.Background = new SolidColorBrush(Color.FromRgb(15, 23, 42));
			BorderEmailAlert.BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85));
			LblEmailAlertTitle.Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248));
			LblEmailAlertSub.Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225));
			break;
		}
	}

	private async Task<List<BreachRecord>> CheckXposedOrNotAnalyticsAsync(string email, CancellationToken token)
	{
		List<BreachRecord> list = new List<BreachRecord>();
		try
		{
			string requestUri = "https://api.xposedornot.com/v1/breach-analytics?email=" + Uri.EscapeDataString(email);
			HttpResponseMessage httpResponseMessage = await _httpClient.GetAsync(requestUri, token);
			if (httpResponseMessage.StatusCode == HttpStatusCode.NotFound || !httpResponseMessage.IsSuccessStatusCode)
			{
				return list;
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(await httpResponseMessage.Content.ReadAsStringAsync());
			if (jsonDocument.RootElement.TryGetProperty("ExposedBreaches", out var value) && value.ValueKind == JsonValueKind.Object && value.TryGetProperty("breaches_details", out var value2) && value2.ValueKind == JsonValueKind.Array)
			{
				foreach (JsonElement item in value2.EnumerateArray())
				{
					list.Add(new BreachRecord
					{
						TargetEmail = email,
						BreachName = GetJsonString(item, "breach", "Không rõ"),
						Domain = GetJsonString(item, "domain", "Không rõ"),
						BreachDate = GetJsonString(item, "xposed_date", "Không rõ"),
						ExposedRecords = GetJsonLong(item, "xposed_records"),
						PasswordRisk = TranslatePasswordRisk(GetJsonString(item, "password_risk", "unknown")),
						Industry = GetJsonString(item, "industry", "Không rõ"),
						ExposedData = GetJsonString(item, "xposed_data", "Không rõ").Replace(";", ", "),
						Description = GetJsonString(item, "details", "Không có mô tả chi tiết."),
						ApiSource = "XposedOrNot"
					});
				}
			}
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch
		{
		}
		return list;
	}

	private async Task<List<BreachRecord>> CheckLeakCheckAsync(string email, CancellationToken token)
	{
		List<BreachRecord> list = new List<BreachRecord>();
		try
		{
			string requestUri = "https://leakcheck.io/api/public?check=" + Uri.EscapeDataString(email);
			HttpResponseMessage httpResponseMessage = await _httpClient.GetAsync(requestUri, token);
			if (!httpResponseMessage.IsSuccessStatusCode)
			{
				return list;
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(await httpResponseMessage.Content.ReadAsStringAsync());
			if (jsonDocument.RootElement.TryGetProperty("success", out var value) && value.GetBoolean() && jsonDocument.RootElement.TryGetProperty("found", out var value2) && value2.GetInt32() > 0 && jsonDocument.RootElement.TryGetProperty("sources", out var value3) && value3.ValueKind == JsonValueKind.Array)
			{
				string exposedData = "Email, Mật khẩu (có thể)";
				if (jsonDocument.RootElement.TryGetProperty("fields", out var value4) && value4.ValueKind == JsonValueKind.Array)
				{
					IEnumerable<string> enumerable = from f in (IEnumerable<JsonElement>)(object)value4.EnumerateArray()
						select f.GetString() into s
						where !string.IsNullOrEmpty(s)
						select s;
					if (enumerable.Any())
					{
						exposedData = string.Join(", ", enumerable);
					}
				}
				foreach (JsonElement item in value3.EnumerateArray())
				{
					string jsonString = GetJsonString(item, "name", "Không rõ");
					string jsonString2 = GetJsonString(item, "date", "Không rõ");
					list.Add(new BreachRecord
					{
						TargetEmail = email,
						BreachName = jsonString,
						Domain = (Enumerable.Contains(jsonString, '.') ? jsonString : "Không rõ"),
						BreachDate = (string.IsNullOrWhiteSpace(jsonString2) ? "Không rõ" : jsonString2),
						PasswordRisk = "Cần kiểm tra",
						Industry = "Không rõ",
						ExposedData = exposedData,
						Description = "Ghi nhận rò rỉ từ nguồn '" + jsonString + "' thông qua hệ thống đối chiếu LeakCheck Public API.",
						ApiSource = "LeakCheck"
					});
				}
			}
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch
		{
		}
		return list;
	}

	private void DgBreaches_SelectionChanged(object sender, SelectionChangedEventArgs e)
	{
		_selectedBreach = DgBreaches.SelectedItem as BreachRecord;
		if (_selectedBreach == null)
		{
			PanelDetail.Visibility = Visibility.Collapsed;
			return;
		}
		PanelDetail.Visibility = Visibility.Visible;
		TxtDetailEmail.Text = "Email bị ảnh hưởng: " + _selectedBreach.TargetEmail;
		TxtDetailTitle.Text = _selectedBreach.BreachName;
		TxtDetailDomain.Text = "Tên miền / Ứng dụng: " + _selectedBreach.Domain;
		TxtDetailDate.Text = _selectedBreach.BreachDate;
		TxtDetailRecords.Text = _selectedBreach.ExposedRecordsFormatted;
		TxtDetailPwdRisk.Text = _selectedBreach.PasswordRisk;
		TxtDetailIndustry.Text = _selectedBreach.Industry;
		TxtDetailExposedData.Text = _selectedBreach.ExposedData;
		TxtDetailDescription.Text = _selectedBreach.Description;
		TxtDetailGuide.Text = BuildRemediationGuide(_selectedBreach);
	}

	private void BtnCopyDetail_Click(object sender, RoutedEventArgs e)
	{
		if (_selectedBreach != null)
		{
			Clipboard.SetText(FormatBreachDetailText(_selectedBreach));
			MessageBox.Show("Đã copy đầy đủ thông tin vụ rò rỉ vào bộ nhớ tạm!", "Đã Copy", MessageBoxButton.OK, MessageBoxImage.Asterisk);
		}
	}

	private void BtnSearchGoogle_Click(object sender, RoutedEventArgs e)
	{
		if (_selectedBreach != null)
		{
			string text = Uri.EscapeDataString("\"" + _selectedBreach.BreachName + "\" data breach");
			Process.Start(new ProcessStartInfo("https://www.google.com/search?q=" + text)
			{
				UseShellExecute = true
			});
		}
	}

	private void BtnExportEmailTxt_Click(object sender, RoutedEventArgs e)
	{
		if (_lastEmailResults.Count == 0)
		{
			return;
		}
		SaveFileDialog saveFileDialog = new SaveFileDialog
		{
			Title = "Lưu báo cáo rò rỉ Email (.TXT)",
			FileName = $"KetxuTools_BreachLog_{DateTime.Now:yyyyMMdd_HHmmss}.txt",
			Filter = "Text file (*.txt)|*.txt"
		};
		if (saveFileDialog.ShowDialog() != true)
		{
			return;
		}
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.AppendLine("============================================================");
		stringBuilder.AppendLine("KETXU'S TOOLS - BÁO CÁO KIỂM TRA RÒ RỈ EMAIL");
		stringBuilder.AppendLine($"Thời điểm xuất: {DateTime.Now:dd/MM/yyyy HH:mm:ss}");
		stringBuilder.AppendLine($"Tổng email đã quét: {_lastScannedEmails.Count} | Tổng vụ rò rỉ phát hiện: {_lastEmailResults.Count}");
		stringBuilder.AppendLine("============================================================");
		stringBuilder.AppendLine();
		int num = 1;
		foreach (BreachRecord lastEmailResult in _lastEmailResults)
		{
			stringBuilder.AppendLine($"--- #{num++} ---");
			stringBuilder.AppendLine(FormatBreachDetailText(lastEmailResult));
			stringBuilder.AppendLine("Hướng dẫn xử lý:");
			stringBuilder.AppendLine(BuildRemediationGuide(lastEmailResult));
			stringBuilder.AppendLine();
		}
		File.WriteAllText(saveFileDialog.FileName, stringBuilder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
		MessageBox.Show("Đã xuất file log (.TXT) thành công!", "Hoàn tất", MessageBoxButton.OK, MessageBoxImage.Asterisk);
	}

	private void BtnExportEmailCsv_Click(object sender, RoutedEventArgs e)
	{
		if (_lastEmailResults.Count == 0)
		{
			return;
		}
		SaveFileDialog saveFileDialog = new SaveFileDialog
		{
			Title = "Lưu bảng kết quả rò rỉ Email (.CSV)",
			FileName = $"KetxuTools_BreachLog_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
			Filter = "CSV file (*.csv)|*.csv"
		};
		if (saveFileDialog.ShowDialog() != true)
		{
			return;
		}
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.AppendLine("Email,NguonLo,TenMien,ThoiDiemLo,SoBanGhi,RuiRoMatKhau,LinhVuc,DuLieuBiLo,NguonCheck,MoTa");
		foreach (BreachRecord lastEmailResult in _lastEmailResults)
		{
			stringBuilder.AppendLine(string.Join(",", CsvEscape(lastEmailResult.TargetEmail), CsvEscape(lastEmailResult.BreachName), CsvEscape(lastEmailResult.Domain), CsvEscape(lastEmailResult.BreachDate), CsvEscape(lastEmailResult.ExposedRecordsFormatted), CsvEscape(lastEmailResult.PasswordRisk), CsvEscape(lastEmailResult.Industry), CsvEscape(lastEmailResult.ExposedData), CsvEscape(lastEmailResult.ApiSource), CsvEscape(lastEmailResult.Description)));
		}
		File.WriteAllText(saveFileDialog.FileName, stringBuilder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
		MessageBox.Show("Đã xuất file bảng (.CSV) thành công!", "Hoàn tất", MessageBoxButton.OK, MessageBoxImage.Asterisk);
	}

	private string FormatBreachDetailText(BreachRecord r)
	{
		return "• Email: " + r.TargetEmail + "\n• Nguồn lộ: " + r.BreachName + " (" + r.Domain + ")\n• Thời điểm lộ: " + r.BreachDate + "\n• Số bản ghi bị lộ: " + r.ExposedRecordsFormatted + "\n• Rủi ro mật khẩu: " + r.PasswordRisk + "\n• Lĩnh vực: " + r.Industry + "\n• Dữ liệu bị lộ: " + r.ExposedData + "\n• Mô tả: " + r.Description + "\n• Nguồn kiểm tra: " + r.ApiSource;
	}

	private string CsvEscape(string input)
	{
		string text = (input ?? "").Replace("\"", "\"\"");
		return "\"" + text + "\"";
	}

	private string BuildRemediationGuide(BreachRecord rec)
	{
		string text = (rec.BreachName + " " + rec.Domain).ToLower();
		StringBuilder stringBuilder = new StringBuilder();
		if (text.Contains("facebook") || text.Contains("fb"))
		{
			stringBuilder.AppendLine("• Vào Cài đặt Facebook > Trung tâm tài khoản > Mật khẩu và bảo mật > Đổi mật khẩu ngay.");
			stringBuilder.AppendLine("• Vào mục 'Nơi bạn đã đăng nhập' và chọn Đăng xuất khỏi tất cả các thiết bị lạ.");
			stringBuilder.AppendLine("• Bật Xác thực 2 yếu tố (2FA) bằng ứng dụng Google Authenticator.");
		}
		else if (text.Contains("google") || text.Contains("gmail"))
		{
			stringBuilder.AppendLine("• Truy cập myaccount.google.com/security để đổi mật khẩu và bật Xác minh 2 bước.");
			stringBuilder.AppendLine("• Kiểm tra mục 'Thiết bị của bạn' và đăng xuất các máy lạ.");
		}
		else if (text.Contains("shopee") || text.Contains("lazada") || text.Contains("tiki"))
		{
			stringBuilder.AppendLine("• Đổi ngay mật khẩu đăng nhập và mã PIN ví thanh toán liên kết.");
			stringBuilder.AppendLine("• Cảnh giác cao độ với các cuộc gọi giả danh shipper hoặc nhân viên chăm sóc khách hàng đọc đúng thông tin cá nhân.");
		}
		else if (text.Contains("linkedin") || text.Contains("canva") || text.Contains("adobe") || text.Contains("dropbox"))
		{
			stringBuilder.AppendLine("• Truy cập trang cài đặt bảo mật của " + rec.BreachName + " để đổi mật khẩu mới và bật 2FA.");
			stringBuilder.AppendLine("• Nếu bạn dùng chung mật khẩu này cho Email hoặc Ngân hàng, hãy đổi ngay trên các tài khoản đó.");
		}
		else
		{
			stringBuilder.AppendLine("1. Đổi mật khẩu ngay tại '" + rec.BreachName + "' (nếu bạn vẫn còn sử dụng dịch vụ này).");
			stringBuilder.AppendLine("2. QUAN TRỌNG: Nếu bạn từng dùng chung mật khẩu đó cho Gmail, Facebook, Ngân hàng... hãy đổi mật khẩu ở TẤT CẢ các nơi đó ngay lập tức.");
			stringBuilder.AppendLine("3. Bật xác thực 2 bước (2FA) và chọn 'Đăng xuất khỏi tất cả thiết bị' trên các tài khoản quan trọng.");
			stringBuilder.AppendLine("4. Cảnh giác với email lừa đảo (phishing) hoặc tin nhắn tống tiền nhắc đến thông tin cũ của bạn.");
		}
		return stringBuilder.ToString().TrimEnd();
	}

	private string TranslatePasswordRisk(string risk)
	{
		return risk.ToLower() switch
		{
			"plaintext" => "RẤT CAO (Chữ thô)", 
			"easytocrack" => "CAO (Dễ bẻ khóa)", 
			"hardtocrack" => "TRUNG BÌNH", 
			"unknown" => "Không rõ", 
			_ => risk, 
		};
	}

	private string GetJsonString(JsonElement elem, string prop, string fallback)
	{
		if (elem.TryGetProperty(prop, out var value))
		{
			if (value.ValueKind == JsonValueKind.String)
			{
				return value.GetString() ?? fallback;
			}
			if (value.ValueKind == JsonValueKind.Number)
			{
				return ((object)value/*cast due to constrained. prefix*/).ToString();
			}
		}
		return fallback;
	}

	private long GetJsonLong(JsonElement elem, string prop)
	{
		if (elem.TryGetProperty(prop, out var value))
		{
			if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var value2))
			{
				return value2;
			}
			if (value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), out var result))
			{
				return result;
			}
		}
		return 0L;
	}

	private bool IsValidEmail(string email)
	{
		if (string.IsNullOrWhiteSpace(email))
		{
			return false;
		}
		return Regex.IsMatch(email, "^[^@\\s]+@[^@\\s]+\\.[^@\\s]+$");
	}

	private async void BtnCheckPasswords_Click(object sender, RoutedEventArgs e)
	{
		List<string> passwords = (from p in TxtPasswords.Text.Split(new string[2] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
			select p.Trim() into p
			where !string.IsNullOrEmpty(p)
			select p).Distinct().ToList();
		if (passwords.Count == 0)
		{
			MessageBox.Show("Vui lòng nhập ít nhất 1 mật khẩu cần kiểm tra.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Exclamation);
			return;
		}
		BtnCheckPasswords.IsEnabled = false;
		BtnExportPwdLog.IsEnabled = false;
		BtnCheckPasswords.Content = "ĐANG KIỂM TRA...";
		DgPasswords.ItemsSource = null;
		_lastPasswordResults.Clear();
		BorderPwdAlert.Background = new SolidColorBrush(Color.FromRgb(15, 23, 42));
		BorderPwdAlert.BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85));
		LblPwdStatus.Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248));
		LblPwdStatus.Text = $"⏳ Đang kiểm tra {passwords.Count} mật khẩu qua HIBP k-Anonymity...";
		LblPwdAdvice.Text = "";
		try
		{
			foreach (string pwd in passwords)
			{
				int leakCount = await QuerySinglePasswordLeakCountAsync(pwd);
				_lastPasswordResults.Add(new PasswordCheckResult
				{
					PasswordValue = pwd,
					LeakCount = leakCount
				});
			}
			DgPasswords.ItemsSource = _lastPasswordResults;
			BtnExportPwdLog.IsEnabled = true;
			int num = Enumerable.Count(_lastPasswordResults, (PasswordCheckResult x) => x.LeakCount > 0);
			if (num > 0)
			{
				BorderPwdAlert.Background = new SolidColorBrush(Color.FromRgb(69, 10, 10));
				BorderPwdAlert.BorderBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68));
				LblPwdStatus.Foreground = new SolidColorBrush(Color.FromRgb(254, 202, 202));
				LblPwdStatus.Text = $"\ud83d\udea8 CẢNH BÁO! PHÁT HIỆN {num}/{passwords.Count} MẬT KHẨU ĐÃ TỪNG BỊ LỘ!";
				LblPwdAdvice.Foreground = new SolidColorBrush(Color.FromRgb(252, 165, 165));
				LblPwdAdvice.Text = "Các mật khẩu có trạng thái [\ud83d\udea8 ĐÃ BỊ LỘ] ở bảng dưới cần được thay thế ngay lập tức và không dùng lại cho bất kỳ tài khoản nào.";
			}
			else
			{
				BorderPwdAlert.Background = new SolidColorBrush(Color.FromRgb(6, 78, 59));
				BorderPwdAlert.BorderBrush = new SolidColorBrush(Color.FromRgb(16, 185, 129));
				LblPwdStatus.Foreground = new SolidColorBrush(Color.FromRgb(167, 243, 208));
				LblPwdStatus.Text = $"✅ AN TOÀN: CẢ {passwords.Count} MẬT KHẨU ĐỀU CHƯA THẤY TRONG KHO LỘ CỦA HIBP.";
				LblPwdAdvice.Foreground = new SolidColorBrush(Color.FromRgb(209, 250, 229));
				LblPwdAdvice.Text = "Dù chưa từng bị lộ, bạn vẫn nên dùng mật khẩu khác nhau cho từng tài khoản và bật xác thực 2 bước (2FA).";
			}
		}
		catch (Exception ex)
		{
			BorderPwdAlert.Background = new SolidColorBrush(Color.FromRgb(69, 26, 3));
			BorderPwdAlert.BorderBrush = new SolidColorBrush(Color.FromRgb(245, 158, 11));
			LblPwdStatus.Foreground = new SolidColorBrush(Color.FromRgb(253, 230, 138));
			LblPwdStatus.Text = "⚠\ufe0f Lỗi kết nối khi kiểm tra mật khẩu.";
			LblPwdAdvice.Text = ex.Message;
		}
		finally
		{
			BtnCheckPasswords.IsEnabled = true;
			BtnCheckPasswords.Content = "KIỂM TRA NGAY";
		}
	}

	private async Task<int> QuerySinglePasswordLeakCountAsync(string password)
	{
		string text = ComputeSha1Hash(password);
		string text2 = text.Substring(0, 5);
		string suffix = text.Substring(5);
		string requestUri = "https://api.pwnedpasswords.com/range/" + text2;
		string[] array = (await _httpClient.GetStringAsync(requestUri)).Split(new string[2] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
		for (int i = 0; i < array.Length; i++)
		{
			string[] array2 = array[i].Split(':');
			if (array2.Length == 2 && array2[0].Equals(suffix, StringComparison.OrdinalIgnoreCase) && int.TryParse(array2[1], out var result))
			{
				return result;
			}
		}
		return 0;
	}

	private void BtnExportPwdLog_Click(object sender, RoutedEventArgs e)
	{
		if (_lastPasswordResults.Count == 0)
		{
			return;
		}
		SaveFileDialog saveFileDialog = new SaveFileDialog
		{
			Title = "Lưu báo cáo kiểm tra Mật khẩu (.TXT)",
			FileName = $"KetxuTools_PasswordLog_{DateTime.Now:yyyyMMdd_HHmmss}.txt",
			Filter = "Text file (*.txt)|*.txt"
		};
		if (saveFileDialog.ShowDialog() != true)
		{
			return;
		}
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.AppendLine("============================================================");
		stringBuilder.AppendLine("KETXU'S TOOLS - BÁO CÁO KIỂM TRA MẬT KHẨU (HIBP k-Anonymity)");
		stringBuilder.AppendLine($"Thời điểm xuất: {DateTime.Now:dd/MM/yyyy HH:mm:ss}");
		stringBuilder.AppendLine("Lưu ý bảo mật: File này chứa danh sách mật khẩu bạn đã nhập để kiểm tra, hãy xóa sau khi xử lý xong.");
		stringBuilder.AppendLine("============================================================");
		stringBuilder.AppendLine();
		foreach (PasswordCheckResult lastPasswordResult in _lastPasswordResults)
		{
			stringBuilder.AppendLine("• Mật khẩu: " + lastPasswordResult.PasswordValue + " | Trạng thái: " + lastPasswordResult.StatusText + " | Số lần lộ: " + lastPasswordResult.LeakCountFormatted);
			stringBuilder.AppendLine("  Khuyến nghị: " + lastPasswordResult.Recommendation);
		}
		File.WriteAllText(saveFileDialog.FileName, stringBuilder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
		MessageBox.Show("Đã xuất file log mật khẩu (.TXT) thành công!", "Hoàn tất", MessageBoxButton.OK, MessageBoxImage.Asterisk);
	}

	private string ComputeSha1Hash(string input)
	{
		using SHA1 sHA = SHA1.Create();
		byte[] array = sHA.ComputeHash(Encoding.UTF8.GetBytes(input));
		StringBuilder stringBuilder = new StringBuilder();
		byte[] array2 = array;
		foreach (byte b in array2)
		{
			stringBuilder.Append(b.ToString("X2"));
		}
		return stringBuilder.ToString();
	}
}
