# Ketxu BreachChecker v1.1.0 đã dịch ngược

Bản sao phân tích riêng tư gồm mã C# và tài nguyên WPF được khôi phục từ binary phát hành. Đây không phải source chính thức của dự án.

## Nguồn gốc

- Repo gốc: https://github.com/kysumeo/Ketxu-BreachChecker
- Tag phát hành: `v1.1.0`
- Commit của tag: `12def04d919a8c885c9d1e746d97f8dbfcad0527`
- SHA-256 ZIP phát hành: `5F99A45F5BFB55C8247D1168A8B50EAA385DA0E98B3F86263F09410EEF459818`
- SHA-256 executable đã khôi phục: `FE9C76ACF7D46A9363C409A16847986291D474363D31793BF90C66E633E57D47`
- Công cụ decompile: ILSpy `11.2.0.10050`

## Ghi chú

- Các file `.cs` và `.xaml` là kết quả decompile. Tên và comment có thể khác source ban đầu.
- File project thay đường dẫn cục bộ do ILSpy sinh cho `System.Text.Json` bằng tham chiếu NuGet phiên bản `8.0.5`, khớp với assembly đi kèm. Không chỉnh sửa logic ứng dụng sau khi decompile.
- Không đưa executable gốc vào repo này.
- Phân tích tĩnh cho thấy chức năng kiểm tra email gửi địa chỉ đã nhập tới XposedOrNot và LeakCheck. Chức năng kiểm tra mật khẩu gửi 5 ký tự đầu của SHA-1 tới HIBP rồi đối chiếu phần còn lại trên máy. Tùy chọn xuất báo cáo mật khẩu ghi mật khẩu dạng rõ vào file.
- Tag gốc được kiểm tra không có source hoặc file giấy phép. Repo này chứa kết quả decompile, không phải source gốc.
- Không chạy executable trong quá trình phân tích.

