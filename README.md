# DormHub – Quản lý ký túc xá (ĐT02)

![CI](https://github.com/phamnguyenhoangnam42547-ux/Back_end-and-font_end/actions/workflows/ci.yml/badge.svg)

Bài tập lớn học phần **Phát triển phần mềm hướng đối tượng (IN4211)** – Trường Đại học Đồng Tháp.
Hệ thống xếp phòng, lập hợp đồng và thu tiền điện nước cho sinh viên ở ký túc xá.

## Quy tắc nghiệp vụ

| # | Quy tắc | Nơi cài đặt |
|---|---------|-------------|
| 1 | Phòng không vượt sức chứa (và không xếp vào phòng đang bảo trì) | `Room.EnsureCanAccommodate`, `ContractService.CreateAsync` |
| 2 | Mỗi sinh viên chỉ có một hợp đồng hiệu lực | `ContractService.CreateAsync` + chỉ mục duy nhất có điều kiện trong CSDL |
| 3 | Mã QR ra vào cổng hết hạn theo hợp đồng | `Contract.QrExpiresAtUtc`, `HmacQrTokenService`, `GateService` |

**Chức năng mở rộng đã chọn**
1. Tính tiền điện bậc thang + nước, chia đều theo số người trong phòng (`BillingCalculator`, `BillingService`).
2. Gia hạn / chấm dứt hợp đồng và tự động chuyển hợp đồng quá hạn sang *Expired* mỗi giờ (`ContractExpiryWorker`).
3. Nhật ký quét QR tại cổng, ghi cả lượt bị từ chối (`GateAccessLog`).

## Kiến trúc

```
src/
  DormHub.Domain          Thực thể, quy tắc nghiệp vụ, BillingCalculator (không phụ thuộc gì)
  DormHub.Application     Service nghiệp vụ, DTO, interface (IAppDbContext, IClock, IQrTokenService...)
  DormHub.Infrastructure  EF Core + PostgreSQL, JWT, BCrypt, QR (HMAC-SHA256 + QRCoder), seed
  DormHub.Api             Controller REST, Swagger, middleware xử lý lỗi
tests/DormHub.Tests       xUnit + EF Core InMemory
```

Sơ đồ lớp tầng Domain: xem [docs/class-diagram.md](docs/class-diagram.md).

## Chạy bằng Docker

Yêu cầu: Docker Desktop.

```bash
cp .env.example .env     # rồi sửa POSTGRES_PASSWORD, JWT_KEY, QR_SECRET (hoặc dùng sẵn .env đi kèm)
docker compose up --build
```

- Swagger: <http://localhost:8080/swagger>
- PostgreSQL trong Docker mở ra cổng **5433** của máy. Trong **pgAdmin 4** tạo server mới:
  Host `localhost`, Port `5433`, Username `postgres`, Password lấy từ `.env`, database `dormhub`.
- Lần chạy đầu API tự tạo bảng và nạp dữ liệu mẫu.

### Chạy không dùng Docker (dùng PostgreSQL có sẵn trong pgAdmin)

```bash
export ConnectionStrings__Default="Host=localhost;Port=5432;Database=dormhub;Username=postgres;Password=<mat-khau>"
dotnet run --project src/DormHub.Api
```

Tạo trước database `dormhub` (pgAdmin → chuột phải *Databases* → *Create*). Bảng được API tự tạo.

## Tài khoản mẫu

| Vai trò | Tài khoản | Mật khẩu |
|---------|-----------|----------|
| Admin | `admin` | `Admin@123` |
| Manager | `manager` | `Manager@123` |
| Student | `SV001`, `SV002`, `SV003` | `Student@123` |

Cách dùng Swagger: gọi `POST /api/auth/login`, copy `accessToken`, bấm **Authorize**, dán token.

## Phân quyền

| Nhóm API | Admin | Manager | Student |
|----------|:-----:|:-------:|:-------:|
| Tạo tòa nhà, phòng, sửa phòng | ✔ | | |
| Sinh viên, xem phòng, hợp đồng, hóa đơn, thu tiền, quét QR cổng | ✔ | ✔ | |
| `GET /api/me/contracts`, `/api/me/invoices`, QR của chính mình | | | ✔ |
| Nộp, huỷ, xem đơn đăng ký của mình (`POST /api/applications`, `GET /api/applications/me`, `POST /api/applications/{id}/cancel`) | | | ✔ |
| Xem mọi đơn, duyệt đơn (tự tạo hợp đồng), từ chối đơn (`GET /api/applications`, `POST /api/applications/{id}/approve`, `POST /api/applications/{id}/reject`) | ✔ | ✔ | |
| Gia hạn hợp đồng còn hạn, chấm dứt khi sinh viên đã trả hết hoá đơn (`POST /api/contracts/{id}/renew`, `POST /api/contracts/{id}/terminate`) | ✔ | ✔ | |
| Xem lịch sử hợp đồng: ai tạo, gia hạn, chấm dứt và lúc nào (`GET /api/contracts/{id}/history`) | ✔ | ✔ | |
| Xem và in tờ hợp đồng (`GET /api/contracts/{id}/document`) | ✔ | ✔ | Của mình |

## Luồng demo nhanh

1. Đăng nhập `manager` → `GET /api/rooms?onlyWithVacancy=true`.
2. `POST /api/students` tạo sinh viên → `POST /api/contracts` xếp phòng.
3. Vi phạm quy tắc: xếp tiếp cùng sinh viên (409 *already has an active contract*) hoặc vào phòng đã đầy (409 *is full*).
4. Đăng nhập `SV001` → `GET /api/contracts/{id}/qr-token`; đăng nhập `manager` → `POST /api/gate/scan` với token đó.
5. `POST /api/invoices/generate` nhập chỉ số điện nước → `POST /api/invoices/{id}/pay`.

## Chạy kiểm thử và độ bao phủ

```bash
# Backend (xUnit: unit test + integration test WebApplicationFactory)
dotnet test --collect:"XPlat Code Coverage" --results-directory ./coverage

# Frontend (Vitest + Playwright)
cd frontend
npm ci
npm test
npm run e2e   # cần backend đang chạy ở http://localhost:8080
```

Báo cáo tổng hợp tạo bằng `reportgenerator` (xem `.github/workflows/ci.yml`). Chi tiết phần điện nước, hoá đơn, thanh toán, dashboard, lịch sử ra vào và triển khai Vercel xem thêm tại [docs/billing-feature.md](docs/billing-feature.md); phần sinh viên, tòa nhà, phòng, chuyển phòng, Redis cache và mã QR cổng xem tại [docs/room-and-gate-feature.md](docs/room-and-gate-feature.md).

## Bảng phân công

| STT | MSSV | Họ và tên | Nhiệm vụ phụ trách (chức năng, lớp, tệp) |
|-----|------|-----------|-------------------------------------------|
| 1 | 0024418255 | Trần Minh Trung Kiên | Điện nước, hoá đơn, thanh toán giả lập, thống kê, lịch sử ra vào (`UtilityReading`, `Invoice`, `GateAccessLog`, `BillingService`, `DashboardService`, `GateService.SearchLogsAsync`, `ReadingsController`, `InvoicesController`, `DashboardController`, `GateController`); giao diện (`frontend/src/features/billing/*`: `ReadingsPage`, `InvoicesPage`, `InvoiceDetail`, `MyInvoicesPage`, `DashboardPage`, `RevenueChart`, `GateLogsPage`); kiểm thử (`BillingServiceTests`, `BillingIntegrationTests`, `invoices.test.tsx`, `dormhub.spec.ts`); cấu hình Vercel (`frontend/vercel.json`) |
| 2 | | Nam | *(Thành viên tự điền MSSV, họ tên đầy đủ và tệp phụ trách theo Bảng 2)* |
| 3 | 0024418977 | Lê Thị Huỳnh Như | Đơn đăng ký (nộp, huỷ, duyệt, từ chối), hợp đồng, gia hạn, chấm dứt, lịch sử hợp đồng, xem và in tờ hợp đồng (`DormApplication`, `Contract`, `ContractHistory`, `ApplicationService`, `ContractService`, `ApplicationsController`, `ContractsController`, `SchemaUpgrades`); giao diện (`frontend/src/features/applications/*`: `MyApplicationsPage`, `ApplicationsPage`, `ReviewDialog`; `frontend/src/features/contracts/*`: `MyContractsPage`, `ContractDocumentView`, `ContractActions`, `ContractHistory`); kiểm thử (`DormApplicationTests`, `ApplicationServiceTests`, `ApplicationIntegrationTests`, phần hợp đồng trong `DomainTests` và `ServiceTests`, `applications.test.tsx`, `contracts.test.tsx`, luồng đơn và hợp đồng trong `dormhub.spec.ts`) |
| 4 | 0024417997 | Phạm Chí Thiện | Sinh viên, tòa nhà, phòng, xếp phòng, kiểm tra sức chứa, chuyển phòng, cache Redis danh sách phòng trống, mã QR ra vào cổng & ghi log quét thất bại (`Building`, `Room.CanAccept`, `Student`, `GateAccessCode`, `IVacantRoomCache`, `VacantRoomCache`, `RoomAndGateSyncHook`, `RoomService`, `StudentService`, `GateService`, `RoomsController`, `StudentsController`, `GateController`, `SchemaUpgrades`); giao diện (`frontend/src/features/students/StudentsPage.tsx`, `frontend/src/features/rooms/BuildingsPage.tsx`, `RoomsPage.tsx`, `frontend/src/features/gate/MyQrPage.tsx`, `GateScannerPage.tsx`); kiểm thử (`RoomManagementTests`, `GateQrTests`, `RoomAndGateIntegrationTests`, `rooms.test.tsx`, `gateAndStudents.test.tsx`) |

## Ghi chú kỹ thuật

- Hợp đồng được tạo trong transaction mức *Serializable* để hai yêu cầu đồng thời không cùng chiếm giường cuối.
- QR không chứa dữ liệu cá nhân: chỉ gồm mã hợp đồng, thời điểm hết hạn và chữ ký HMAC-SHA256.
- Mật khẩu băm BCrypt; JWT ký HS256; lỗi nghiệp vụ trả `409`, không tìm thấy `404`, sai quyền `403`.
- Dự án dùng `EnsureCreated` để tạo bảng cho gọn; nếu cần quản lý phiên bản lược đồ, chuyển sang EF Core Migrations.
