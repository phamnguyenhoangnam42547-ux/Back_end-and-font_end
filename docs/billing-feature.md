# Điện nước, hóa đơn, thanh toán, thống kê, lịch sử ra vào

Phần việc của Thành viên 2 (Kiên). Nhánh: `feature/invoice`.

## Chức năng

| Chức năng | Backend | Giao diện |
|-----------|---------|-----------|
| Chỉ số điện, nước theo phòng và tháng | `UtilityReading`, `BillingService.RecordReadingAsync`, `ReadingsController` | `ReadingsPage` (menu **Điện nước**) |
| Tính tiền điện bậc thang + nước, chia theo số sinh viên đang ở chưa có hóa đơn trong tháng (bỏ qua người đã có hóa đơn từ phòng trước); tiền phòng lấy theo giá ghi trên hợp đồng | `BillingCalculator`, `BillingService.PreviewAsync / GenerateForRoomAsync` | `ReadingsPage` (nút *Tính thử*, *Tạo hóa đơn*) |
| Hóa đơn: danh sách, lọc, chi tiết | `BillingService.ListAsync / GetAsync`, `InvoicesController` | `InvoicesPage`, `InvoiceDetail` |
| Thanh toán giả lập (thu ngân đánh dấu đã thu) | `BillingService.PayAsync` | `InvoiceDetail` (*Thu tiền* -> *Xác nhận thanh toán*) |
| Hóa đơn của sinh viên | `GET /api/me/invoices` | `MyInvoicesPage` (sinh viên chỉ thấy trang này) |
| Dashboard quản trị | `DashboardService`, `DashboardController` | `DashboardPage` + `RevenueChart` (menu **Thống kê**) |
| Lịch sử ra vào cổng, có bộ lọc | `GateService.SearchLogsAsync`, `GET /api/gate/logs` | `GateLogsPage` (menu **Kiểm soát cổng**) |
| Ghi log khi tạo hóa đơn, thanh toán, ghi chỉ số | `ILogger<BillingService>` | |
| Kiểm thử tích hợp API hóa đơn, thanh toán, thống kê, cổng | `BillingIntegrationTests` (`WebApplicationFactory`) | |

## API mới / thay đổi

| Phương thức | Đường dẫn | Quyền | Ghi chú |
|-------------|-----------|-------|---------|
| GET | `/api/readings?roomId=&year=` | Admin, Manager | Lịch sử chỉ số (kèm lượng tiêu thụ) |
| POST | `/api/readings` | Admin, Manager | Ghi chỉ số điện + nước của phòng cho một tháng |
| POST | `/api/invoices/preview` | Admin, Manager | Tính thử, không lưu; trả về phần của từng sinh viên |
| POST | `/api/invoices/generate` | Admin, Manager | Nay cho phép bỏ trống hai chỉ số nếu tháng đó đã ghi chỉ số |
| GET | `/api/dashboard?year=` | Admin, Manager | Phòng trống, sinh viên, doanh thu, chưa thu, quá hạn, doanh thu từng tháng |
| GET | `/api/gate/logs?take=&granted=&from=&to=&studentCode=` | Admin, Manager | `from`, `to` dạng `yyyy-MM-dd`, tính theo giờ Việt Nam; kết quả có tên sinh viên và phòng |

Quy tắc chỉ số: chỉ số là số trên công tơ nên không được thấp hơn kỳ trước; mỗi phòng chỉ có một chỉ số cho mỗi tháng;
không ghi chỉ số của tháng sớm hơn tháng đã ghi gần nhất.

## Cơ sở dữ liệu

Bảng mới `utility_readings`. Dự án dùng `EnsureCreated` nên không tự thêm bảng vào database đã có; `SchemaUpgrades.ApplyAsync`
(gọi khi API khởi động) tạo bảng này bằng `CREATE TABLE IF NOT EXISTS`, nên không cần xóa database cũ.

## Chạy kiểm thử

```powershell
# Backend (xUnit)
dotnet test

# Frontend: 5 test Vitest cho giao diện hóa đơn và thanh toán
cd frontend
npm ci
npm test

# Frontend: 3 test Playwright (cần API chạy ở http://localhost:8080, ví dụ docker compose up)
npx playwright install chromium
npm run e2e
```

Playwright tự tạo dữ liệu riêng (phòng, sinh viên, hợp đồng, hóa đơn) qua API nên chạy lại nhiều lần được.
Đổi địa chỉ bằng biến môi trường `E2E_BASE_URL` (giao diện) và `E2E_API_URL` (API).

## Triển khai giao diện lên Vercel

Vercel chỉ chạy phần giao diện (`frontend`). API cần có địa chỉ **HTTPS** công khai (Render, Railway, Azure, ...).

1. Vercel -> **Add New Project** -> chọn repo trên GitHub.
2. **Root Directory**: `frontend`. Framework tự nhận là Vite (đã có `frontend/vercel.json`).
3. **Environment Variables**: `VITE_API_URL` = địa chỉ API kết thúc bằng `/api`, ví dụ `https://dormhub-api.example.com/api`.
4. Deploy. Sau khi có link Vercel, thêm link đó vào API bằng biến môi trường
   `Cors__Origins=https://ten-du-an.vercel.app` (hoặc `CORS_ORIGINS` trong `.env` khi chạy bằng docker compose),
   nhiều domain thì cách nhau bằng dấu phẩy. Không có bước này trình duyệt sẽ chặn lời gọi API (lỗi CORS).
