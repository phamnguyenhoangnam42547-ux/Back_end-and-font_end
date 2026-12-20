# Sinh viên, tòa nhà, phòng, chuyển phòng và mã QR ra vào cổng

Phần việc của Thành viên 4 (**Phạm Chí Thiện** – MSSV `0024417997`). Nhánh: `feature/room`.

## Chức năng

| Chức năng | Backend | Giao diện |
|-----------|---------|-----------|
| Quản lý sinh viên (danh sách, tìm kiếm, thêm, sửa) | `Student`, `StudentService`, `StudentsController` | `StudentsPage` (menu **Sinh viên**) |
| Quản lý tòa nhà (danh sách, thêm, sửa) | `Building`, `RoomService`, `RoomsController` | `BuildingsPage` (menu **Tòa nhà**) |
| Quản lý phòng, sức chứa & kiểm tra `Room.CanAccept()` | `Room.CanAccept`, `Room.EnsureCanAccommodate`, `RoomService`, `RoomsController` | `RoomsPage` (menu **Quản lý phòng**) |
| Xếp phòng & xem sinh viên đang ở | `ContractService.CreateAsync`, `RoomService.ListResidentsAsync` | `RoomsPage` (nút *Xếp phòng*, *Đang ở*) |
| Chuyển phòng (transaction Serializable, cập nhật giá hợp đồng & ghi lịch sử) | `Contract.TransferRoom`, `ContractAction.Transferred`, `RoomService.TransferRoomAsync`, `POST /api/rooms/transfer` | `RoomsPage` (nút *Chuyển phòng*), hiển thị lịch sử trong `ContractHistory` |
| Cache danh sách phòng trống bằng Redis | `IVacantRoomCache`, `VacantRoomCache` (Redis qua `IDistributedCache` + fallback bộ nhớ trong), `RoomAndGateSyncHook` tự xóa cache khi xếp/chuyển/trả phòng và thêm/sửa phòng | Tự động áp dụng cho bộ lọc *Chỉ hiện phòng còn chỗ trống* |
| Quản lý vòng đời mã QR (đổi hạn khi gia hạn, vô hiệu khi chấm dứt) | `GateAccessCode`, `RoomAndGateSyncHook`, `GateService`, `GateController`, `SchemaUpgrades` | `MyQrPage` (menu **Mã QR của tôi** của sinh viên) |
| Quét QR cổng & ghi log khi thất bại | `GateService.ScanAsync` + `ILogger<GateService>` | `GateScannerPanel` (trong mục **Kiểm soát cổng**, đi kèm lịch sử ra vào) |
| Kiểm thử đơn vị & tích hợp | `RoomManagementTests`, `GateQrTests`, `RoomAndGateIntegrationTests` (`WebApplicationFactory`) | `rooms.test.tsx`, `gateAndStudents.test.tsx` (Vitest) |

## API mới / mở rộng

| Phương thức | Đường dẫn | Quyền | Ghi chú |
|-------------|-----------|-------|---------|
| PUT | `/api/students/{id}` | Admin, Manager | Cập nhật họ tên, email, số điện thoại sinh viên |
| PUT | `/api/buildings/{id}` | Admin | Cập nhật tên, địa chỉ tòa nhà |
| PATCH | `/api/rooms/{id}` | Admin | Hỗ trợ cập nhật sức chứa, trạng thái và giá phòng mỗi tháng |
| GET | `/api/rooms/{id}/residents` | Admin, Manager | Danh sách sinh viên đang lưu trú trong phòng |
| POST | `/api/rooms/transfer` | Admin, Manager | Chuyển sinh viên đang có hợp đồng hiệu lực sang phòng khác còn chỗ |
| GET | `/api/me/qr` | Student | Lấy mã QR và thông tin hợp đồng hiệu lực của chính sinh viên |
| GET | `/api/gate/qr/{contractId}` | Authenticated | Lấy thông tin mã QR theo hợp đồng (sinh viên chỉ xem được của mình) |

## Cơ sở dữ liệu & Redis

- Bảng mới `gate_access_codes` được `SchemaUpgrades.ApplyAsync` tạo tự động bằng `CREATE TABLE IF NOT EXISTS` khi API khởi động (tương thích với cơ sở dữ liệu cũ, không cần xóa volume).
- `VacantRoomCache` tự động kết nối Redis khi biến môi trường `Redis__ConnectionString` (hoặc `ConnectionStrings__Redis`) được cấu hình (phần thêm dịch vụ Redis vào `docker-compose.yml` thuộc nhóm trưởng). Khi chạy local hoặc trong kiểm thử không cấu hình Redis, hệ thống tự fallback sang `DistributedMemoryCache`.

## Chạy kiểm thử

```powershell
# Backend (xUnit: unit tests + integration tests WebApplicationFactory)
dotnet test --collect:"XPlat Code Coverage" --results-directory ./coverage

# Frontend (Vitest + lint + build)
cd frontend
npm ci
npm test
npm run lint
npm run build
```
