# Kiến trúc & Design Patterns – DormHub (IN4211)

Tài liệu tóm tắt để phục vụ báo cáo kỹ thuật và bảo vệ đồ án học phần **Phát triển phần mềm hướng đối tượng (IN4211)** – Trường Đại học Đồng Tháp.

## 1. Kiến trúc Clean Architecture (4 lớp)

```
DormHub.Domain          Thực thể, quy tắc nghiệp vụ bất biến, BillingCalculator (không phụ thuộc framework)
DormHub.Application     Use case / Service, DTO, interface (IAppDbContext, IClock, IQrTokenService, IVacantRoomCache)
DormHub.Infrastructure  EF Core + PostgreSQL, Redis/DistributedCache, JWT, BCrypt, HMAC QR, QRCoder, SchemaUpgrades
DormHub.Api             Controller REST, Swagger/OpenAPI, ProblemDetails middleware, BackgroundService
```

Nguyên tắc **Dependency Inversion (DIP)**: tầng `Application` chỉ phụ thuộc `Domain` và các abstraction (`IAppDbContext`, `IClock`, ...); mọi chi tiết hạ tầng được gắn qua DI container trong `DependencyInjection.AddDormHub`.

## 2. Các Design Patterns đã áp dụng

| Pattern | Nơi cài đặt trong DormHub | Mục đích |
|---|---|---|
| **Factory Method** (Creational) | `Contract.Create`, `Invoice.Create`, `DormApplication.Submit`, `UtilityReading.Create`, `ContractTemplate.Create` | Đóng gói constructor (`private`), bảo đảm thực thể luôn hợp lệ ngay khi khởi tạo. |
| **Singleton** (Creational) | `SystemClock` (`IClock`), `HmacQrTokenService` (`IQrTokenService`), `BcryptPasswordHasher`, `VacantRoomCache` (`IVacantRoomCache`) | Dùng chung 1 instance an toàn thread qua DI container. |
| **Strategy / Abstraction qua DI** (Behavioral) | `IQrTokenService`, `IQrImageRenderer`, `IPasswordHasher`, `IDistributedCache` (Redis hoặc Memory fallback) | Dễ thay thế cài đặt mà không sửa tầng nghiệp vụ. |
| **Unit of Work** (Enterprise) | `IAppDbContext` / `AppDbContext.SaveChangesAsync` | Gom nhiều thay đổi (vd: duyệt đơn + tạo hợp đồng + ghi lịch sử) trong 1 lần lưu và 1 transaction. |
| **Domain Event / SaveChanges Hook** (Observer-like) | `RoomAndGateSyncHook.BeforeSaveAsync` | Tự động đồng bộ `GateAccessCode` (cấp/gia hạn/thu hồi QR) và xóa cache phòng trống khi lưu phòng/hợp đồng. |
| **Optimistic Concurrency** | `IsConcurrencyToken()` trên `Contract.Status`, `DormApplication.Status`, `Room.LastElectricReading`, `Room.LastWaterReading` | Ngăn hai yêu cầu đồng thời ghi đè trạng thái hợp đồng, đơn hoặc chỉ số công tơ. |
| **Global Exception Handler / Middleware** | `ExceptionHandlingMiddleware` | Chuyển exception nghiệp vụ sang `ProblemDetails` (RFC 9457) với HTTP status chuẩn (`401`, `403`, `404`, `409`). |
| **Pagination** | `PagedResult<T>` + `PaginationExtensions.ToPagedResultAsync` | Chuẩn hóa phân trang SQL (`Skip`/`Take`, `TotalCount`, `TotalPages`) trên các endpoint `/paged`. |

## 3. Phân trang trên API (không phá vỡ tương thích cũ)

Các endpoint danh sách cũ tiếp tục trả mảng JSON để giữ tương thích với giao diện hiện tại, đồng thời bổ sung các endpoint phân trang (`page` bắt đầu từ `1`, `pageSize` mặc định `20`, tối đa `100`):

- `GET /api/students/paged?search=&page=1&pageSize=20`
- `GET /api/rooms/paged?onlyWithVacancy=&buildingId=&page=1&pageSize=20`
- `GET /api/contracts/paged?status=&studentId=&page=1&pageSize=20`
- `GET /api/invoices/paged?month=&year=&status=&page=1&pageSize=20`
- `GET /api/applications/paged?status=&studentId=&page=1&pageSize=20`

Cấu trúc trả về:

```json
{
  "items": [],
  "page": 1,
  "pageSize": 20,
  "totalCount": 0,
  "totalPages": 0
}
```

## 4. Bảo mật & kiểm soát dữ liệu

- **Xác thực & phân quyền**: JWT HS256, RBAC 3 vai trò (`Admin`, `Manager`, `Student`), kiểm tra quyền sở hữu ở tầng service (`ForbiddenException`).
- **Mã QR cổng**: chỉ chứa `contractId`, thời điểm hết hạn và chữ ký `HMAC-SHA256` (so sánh `FixedTimeEquals`), không chứa thông tin cá nhân.
- **Upload tệp hợp đồng**: giới hạn 10 MB, kiểm tra MIME + phần mở rộng + **magic bytes**, làm sạch tên file chống path-traversal (`Path.GetFileName`), lưu trực tiếp trong PostgreSQL.
- **Hợp đồng & hóa đơn**:
  - Quy trình xác nhận 2 bước (`PendingStaffConfirmation` → `PendingStudentConfirmation` → `Active`) và nhân viên có thể hủy hợp đồng tạo nhầm (`POST /api/contracts/{id}/staff-cancel`).
  - Mẫu hợp đồng có quản lý phiên bản (`contract_templates`), ghim `TemplateVersion` lúc ký để sửa mẫu không làm đổi nội dung hợp đồng cũ.
  - Tính tiền điện bậc thang + nước theo `contract.MonthlyPrice`, chặn lập trùng hóa đơn theo phòng/tháng ngay cả sau khi chuyển phòng (`UtilityReading.IsInvoiced`).

## 5. Kiểm thử & triển khai

- **Backend**: xUnit + `WebApplicationFactory` + EF Core InMemory (`dotnet test -c Release`), thu coverage bằng `coverlet.collector` + ReportGenerator.
- **Frontend**: Vitest + React Testing Library (`npm test`) và Playwright E2E (`npm run e2e`).
- **Đóng gói**: `Dockerfile` multi-stage (`sdk:8.0` → `aspnet:8.0`), `docker-compose.yml`, CI qua GitHub Actions (`.github/workflows/ci.yml`).

## 6. Ghi chú đối chiếu Roadmap IN4211

Một số lựa chọn kỹ thuật đơn giản hóa có chủ đích theo phạm vi đồ án:

- Dùng **.NET 8 LTS** thay cho .NET 10 để tương thích rộng rãi với môi trường Docker/CI hiện có.
- Dùng **BCrypt** (industry-standard password hashing) và JWT access token gọn nhẹ thay cho Argon2id / ASP.NET Core Identity / OAuth2.
- Dùng **`EnsureCreated` + `SchemaUpgrades`** (SQL idempotent) thay vì EF Core Migrations để thuận tiện chạy Docker lần đầu.
- Dùng các **fake/spy class tự viết** (`FakeClock`, `FakeQrRenderer`, `ListLogger`, `SpyVacantRoomCache`) thay vì `Moq` để test ngắn gọn, rõ ràng và không thêm dependency ngoài.
