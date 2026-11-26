namespace KiemTraLoThongTin;

public class BreachRecord
{
	public string TargetEmail { get; set; } = "";

	public string BreachName { get; set; } = "Không rõ";

	public string Domain { get; set; } = "Không rõ";

	public string BreachDate { get; set; } = "Không rõ";

	public long ExposedRecords { get; set; }

	public string ExposedRecordsFormatted
	{
		get
		{
			if (ExposedRecords <= 0)
			{
				return "Không rõ";
			}
			return ExposedRecords.ToString("N0");
		}
	}

	public string PasswordRisk { get; set; } = "Không rõ";

	public string Industry { get; set; } = "Không rõ";

	public string ExposedData { get; set; } = "Không rõ";

	public string Description { get; set; } = "Không có mô tả chi tiết từ nguồn API.";

	public string ApiSource { get; set; } = "";
}
