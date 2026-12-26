import { useEffect, useState } from "react";
import { ArrowLeftRight, Pencil, Plus, UserPlus, Users, X } from "lucide-react";
import {
  createContract,
  createRoom,
  getBuildings,
  getContracts,
  getErrorMessage,
  getRoomResidents,
  getRooms,
  getStudents,
  transferRoom,
  updateRoom,
  type Building,
  type Contract,
  type Room,
  type RoomResident,
  type Student,
} from "../../services/api";
import { money, vietnamToday } from "../billing/format";
import "../billing/billing.css";
import "./rooms.css";

interface RoomsPageProps {
  isAdmin: boolean;
  onChanged?: () => void;
}

const todayIso = () => vietnamToday();

const addMonthsIso = (isoDate: string, months: number) => {
  const [year, month, day] = isoDate.slice(0, 10).split("-").map(Number);
  const totalMonths = year * 12 + (month - 1) + months;
  const targetYear = Math.floor(totalMonths / 12);
  const targetMonthIndex = ((totalMonths % 12) + 12) % 12;
  const lastDay = new Date(Date.UTC(targetYear, targetMonthIndex + 1, 0)).getUTCDate();
  return new Date(Date.UTC(targetYear, targetMonthIndex, Math.min(day, lastDay)))
    .toISOString()
    .slice(0, 10);
};

const roomStatusLabel = (room: Room) => {
  if (room.status === "Maintenance") return { text: "Đang bảo trì", className: "status-pill rm-pill-warn" };
  if (room.occupied >= room.capacity) return { text: "Đã đầy", className: "status-pill rm-pill-full" };
  return { text: "Còn chỗ", className: "status-pill" };
};

/** Quản lý phòng: danh sách, lọc tòa nhà/phòng trống, xem sức chứa, thêm/sửa phòng, xếp phòng và chuyển phòng. */
export default function RoomsPage({ isAdmin, onChanged }: RoomsPageProps) {
  const [buildings, setBuildings] = useState<Building[]>([]);
  const [rooms, setRooms] = useState<Room[]>([]);
  const [allRooms, setAllRooms] = useState<Room[]>([]);
  const [students, setStudents] = useState<Student[]>([]);
  const [contracts, setContracts] = useState<Contract[]>([]);

  const [buildingId, setBuildingId] = useState("");
  const [onlyWithVacancy, setOnlyWithVacancy] = useState(false);
  const [reloadTick, setReloadTick] = useState(0);
  const [settledKey, setSettledKey] = useState<string | null>(null);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const fetchKey = `${buildingId}|${onlyWithVacancy}|${reloadTick}`;
  const loading = settledKey !== fetchKey;

  // Create / edit room modal
  const [roomModal, setRoomModal] = useState<"create" | "edit" | null>(null);
  const [editingRoom, setEditingRoom] = useState<Room | null>(null);
  const [formBuildingId, setFormBuildingId] = useState("");
  const [formNumber, setFormNumber] = useState("");
  const [formCapacity, setFormCapacity] = useState("4");
  const [formPrice, setFormPrice] = useState("300000");
  const [formStatus, setFormStatus] = useState("Available");
  const [roomFormError, setRoomFormError] = useState("");
  const [savingRoom, setSavingRoom] = useState(false);

  // Assign room modal (xếp phòng)
  const [assignOpen, setAssignOpen] = useState(false);
  const [assignRoomId, setAssignRoomId] = useState("");
  const [assignStudentId, setAssignStudentId] = useState("");
  const [assignStartDate, setAssignStartDate] = useState(todayIso);
  const [assignEndDate, setAssignEndDate] = useState(() => addMonthsIso(todayIso(), 6));
  const [assignError, setAssignError] = useState("");
  const [assigning, setAssigning] = useState(false);

  // Transfer room modal (chuyển phòng)
  const [transferOpen, setTransferOpen] = useState(false);
  const [transferContractId, setTransferContractId] = useState("");
  const [transferTargetRoomId, setTransferTargetRoomId] = useState("");
  const [transferError, setTransferError] = useState("");
  const [transferring, setTransferring] = useState(false);

  // Residents modal
  const [residentsRoom, setResidentsRoom] = useState<Room | null>(null);
  const [residents, setResidents] = useState<RoomResident[]>([]);
  const [residentsLoading, setResidentsLoading] = useState(false);
  const [residentsError, setResidentsError] = useState("");

  useEffect(() => {
    let cancelled = false;
    Promise.all([
      getRooms({
        onlyWithVacancy: onlyWithVacancy || undefined,
        buildingId: buildingId || undefined,
      }),
      getRooms(),
      getBuildings(),
      getStudents(),
      getContracts(),
    ])
      .then(([filteredRooms, fullRooms, buildingList, studentList, contractList]) => {
        if (cancelled) return;
        setRooms(filteredRooms);
        setAllRooms(fullRooms);
        setBuildings(buildingList);
        setStudents(studentList);
        setContracts(contractList);
        setError("");
      })
      .catch((err: unknown) => {
        if (!cancelled) setError(getErrorMessage(err, "Không thể tải danh sách phòng."));
      })
      .finally(() => {
        if (!cancelled) setSettledKey(fetchKey);
      });
    return () => {
      cancelled = true;
    };
  }, [buildingId, onlyWithVacancy, fetchKey]);

  const today = vietnamToday();
  const activeContracts = contracts.filter((c) => c.status === "Active" && c.endDate >= today);
  const holdingContracts = contracts.filter(
    (c) =>
      (c.status === "Active" ||
        c.status === "PendingStaffConfirmation" ||
        c.status === "PendingStudentConfirmation") &&
      c.endDate >= today
  );
  const activeStudentIds = new Set(holdingContracts.map((c) => c.studentId));
  const unassignedStudents = students.filter((s) => !activeStudentIds.has(s.id));
  const selectableRoomsForAssign = allRooms;

  const openCreateRoom = () => {
    setRoomModal("create");
    setEditingRoom(null);
    setFormBuildingId(buildings[0]?.id ?? "");
    setFormNumber("");
    setFormCapacity("4");
    setFormPrice("300000");
    setFormStatus("Available");
    setRoomFormError("");
  };

  const openEditRoom = (room: Room) => {
    setRoomModal("edit");
    setEditingRoom(room);
    setFormCapacity(String(room.capacity));
    setFormPrice(String(room.monthlyPrice));
    setFormStatus(room.status);
    setRoomFormError("");
  };

  const handleSaveRoom = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setRoomFormError("");
    const capacityNum = Number(formCapacity);
    const priceNum = Number(formPrice);

    if (!Number.isInteger(capacityNum) || capacityNum <= 0) {
      setRoomFormError("Sức chứa phải là số nguyên lớn hơn 0.");
      return;
    }
    if (Number.isNaN(priceNum) || priceNum < 0) {
      setRoomFormError("Giá phòng không hợp lệ.");
      return;
    }

    try {
      setSavingRoom(true);
      if (roomModal === "create") {
        if (!formBuildingId) {
          setRoomFormError("Vui lòng chọn tòa nhà.");
          return;
        }
        if (!formNumber.trim()) {
          setRoomFormError("Vui lòng nhập số phòng.");
          return;
        }
        await createRoom({
          buildingId: formBuildingId,
          number: formNumber.trim(),
          capacity: capacityNum,
          monthlyPrice: priceNum,
        });
        setMessage(`Đã thêm phòng ${formNumber.trim()}.`);
      } else if (editingRoom) {
        await updateRoom(editingRoom.id, {
          capacity: capacityNum,
          monthlyPrice: priceNum,
          status: formStatus,
        });
        setMessage(`Đã cập nhật phòng ${editingRoom.building} - ${editingRoom.number}.`);
      }
      setRoomModal(null);
      setReloadTick((v) => v + 1);
      onChanged?.();
    } catch (err: unknown) {
      setRoomFormError(getErrorMessage(err, "Không thể lưu thông tin phòng."));
    } finally {
      setSavingRoom(false);
    }
  };

  const openAssignModal = (room?: Room) => {
    const start = todayIso();
    setAssignRoomId(room?.id ?? allRooms.find((r) => r.status === "Available" && r.occupied < r.capacity)?.id ?? allRooms[0]?.id ?? "");
    setAssignStudentId(unassignedStudents[0]?.id ?? students[0]?.id ?? "");
    setAssignStartDate(start);
    setAssignEndDate(addMonthsIso(start, 6));
    setAssignError("");
    setAssignOpen(true);
  };

  const handleAssignSubmit = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setAssignError("");
    if (!assignStudentId || !assignRoomId) {
      setAssignError("Vui lòng chọn sinh viên và phòng cần xếp.");
      return;
    }

    try {
      setAssigning(true);
      const created = await createContract({
        studentId: assignStudentId,
        roomId: assignRoomId,
        startDate: assignStartDate,
        endDate: assignEndDate,
      });
      setAssignOpen(false);
      setMessage(
        `Đã xếp sinh viên ${created.studentCode} (${created.studentName}) vào phòng ${created.building} - ${created.roomNumber}.`
      );
      setReloadTick((v) => v + 1);
      onChanged?.();
    } catch (err: unknown) {
      setAssignError(getErrorMessage(err, "Không thể xếp phòng cho sinh viên."));
    } finally {
      setAssigning(false);
    }
  };

  const openTransferModal = (contractId?: string) => {
    const chosenId = contractId ?? activeContracts[0]?.id ?? "";
    const chosenContract = activeContracts.find((c) => c.id === chosenId);
    const defaultTarget = allRooms.find(
      (r) => r.id !== chosenContract?.roomId && r.status === "Available" && r.occupied < r.capacity
    );
    setTransferContractId(chosenId);
    setTransferTargetRoomId(defaultTarget?.id ?? "");
    setTransferError("");
    setResidentsRoom(null);
    setTransferOpen(true);
  };

  const handleTransferSubmit = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setTransferError("");
    if (!transferContractId || !transferTargetRoomId) {
      setTransferError("Vui lòng chọn hợp đồng và phòng đích.");
      return;
    }

    try {
      setTransferring(true);
      const updated = await transferRoom({
        contractId: transferContractId,
        targetRoomId: transferTargetRoomId,
      });
      setTransferOpen(false);
      setMessage(
        `Đã chuyển sinh viên ${updated.studentCode} sang phòng ${updated.building} - ${updated.roomNumber}.`
      );
      setReloadTick((v) => v + 1);
      onChanged?.();
    } catch (err: unknown) {
      setTransferError(getErrorMessage(err, "Không thể chuyển phòng."));
    } finally {
      setTransferring(false);
    }
  };

  const openResidents = async (room: Room) => {
    setResidentsRoom(room);
    setResidents([]);
    setResidentsError("");
    setResidentsLoading(true);
    try {
      const list = await getRoomResidents(room.id);
      setResidents(list);
    } catch (err: unknown) {
      setResidentsError(getErrorMessage(err, "Không thể tải danh sách sinh viên trong phòng."));
    } finally {
      setResidentsLoading(false);
    }
  };

  const selectedTransferContract = activeContracts.find((c) => c.id === transferContractId);
  const transferRoomChoices = allRooms.filter((r) => r.id !== selectedTransferContract?.roomId);

  return (
    <section className="content-card table-card">
      <div className="card-heading">
        <div>
          <h3>Quản lý phòng & sức chứa</h3>
          <p>{rooms.length} phòng hiển thị</p>
        </div>
        <div className="rm-toolbar-actions">
          <button type="button" className="bl-btn bl-btn-ghost" onClick={() => openAssignModal()}>
            <UserPlus size={16} style={{ verticalAlign: "middle", marginRight: 6 }} />
            Xếp phòng
          </button>
          <button
            type="button"
            className="bl-btn bl-btn-ghost"
            onClick={() => openTransferModal()}
            disabled={activeContracts.length === 0}
          >
            <ArrowLeftRight size={16} style={{ verticalAlign: "middle", marginRight: 6 }} />
            Chuyển phòng
          </button>
          {isAdmin && (
            <button type="button" className="bl-btn bl-btn-primary" onClick={openCreateRoom}>
              <Plus size={16} style={{ verticalAlign: "middle", marginRight: 6 }} />
              Thêm phòng
            </button>
          )}
        </div>
      </div>

      <div className="rm-toolbar">
        <div className="rm-toolbar-filters">
          <div className="bl-field">
            <label htmlFor="room-filter-building">Tòa nhà</label>
            <select
              id="room-filter-building"
              value={buildingId}
              onChange={(event) => setBuildingId(event.target.value)}
            >
              <option value="">Tất cả tòa nhà</option>
              {buildings.map((building) => (
                <option key={building.id} value={building.id}>
                  {building.name}
                </option>
              ))}
            </select>
          </div>

          <label className="rm-checkbox">
            <input
              type="checkbox"
              checked={onlyWithVacancy}
              onChange={(event) => setOnlyWithVacancy(event.target.checked)}
            />
            <span>Chỉ hiện phòng còn chỗ trống</span>
          </label>
        </div>
      </div>

      {message && <div className="bl-success">{message}</div>}
      {error && (
        <div className="data-error" role="alert">
          {error}
        </div>
      )}
      {loading && <div className="loading-line">Đang tải danh sách phòng...</div>}

      {!loading && rooms.length === 0 ? (
        <div className="empty-table">Không có phòng nào phù hợp với bộ lọc.</div>
      ) : (
        <div className="table-scroll">
          <table>
            <thead>
              <tr>
                <th>Tòa nhà</th>
                <th>Phòng</th>
                <th>Sức chứa</th>
                <th>Giá mỗi tháng</th>
                <th>Trạng thái</th>
                <th>Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {rooms.map((room) => {
                const percent = room.capacity > 0 ? Math.min(100, Math.round((room.occupied / room.capacity) * 100)) : 0;
                const freeBeds = Math.max(0, room.capacity - room.occupied);
                const status = roomStatusLabel(room);
                const canAssign = room.status === "Available" && room.occupied < room.capacity;

                return (
                  <tr key={room.id}>
                    <td>{room.building}</td>
                    <td>
                      <strong>{room.number}</strong>
                    </td>
                    <td>
                      <div className="rm-capacity">
                        <div className="rm-capacity-head">
                          <strong>
                            {room.occupied}/{room.capacity}
                          </strong>
                          <span>{freeBeds > 0 ? `Còn ${freeBeds} chỗ` : "Hết chỗ"}</span>
                        </div>
                        <div className="rm-capacity-bar">
                          <div
                            className={`rm-capacity-fill ${freeBeds === 0 ? "full" : ""}`}
                            style={{ width: `${percent}%` }}
                          />
                        </div>
                      </div>
                    </td>
                    <td>{money(room.monthlyPrice)}</td>
                    <td>
                      <span className={status.className}>{status.text}</span>
                    </td>
                    <td>
                      <div className="rm-row-actions">
                        <button
                          type="button"
                          className="bl-btn bl-btn-small"
                          aria-label={`Xếp phòng ${room.number}`}
                          disabled={!canAssign}
                          onClick={() => openAssignModal(room)}
                        >
                          Xếp phòng
                        </button>
                        <button
                          type="button"
                          className="bl-btn bl-btn-small"
                          aria-label={`Xem sinh viên phòng ${room.number}`}
                          onClick={() => void openResidents(room)}
                        >
                          <Users size={13} style={{ verticalAlign: "middle", marginRight: 4 }} />
                          Đang ở
                        </button>
                        {isAdmin && (
                          <button
                            type="button"
                            className="bl-btn bl-btn-small"
                            aria-label={`Sửa phòng ${room.number}`}
                            onClick={() => openEditRoom(room)}
                          >
                            <Pencil size={13} style={{ verticalAlign: "middle", marginRight: 4 }} />
                            Sửa
                          </button>
                        )}
                      </div>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}

      {/* Modal thêm / sửa phòng */}
      {roomModal && (
        <div className="modal-overlay" role="dialog" aria-modal="true" aria-labelledby="room-modal-title">
          <div className="bl-modal">
            <div className="bl-modal-head">
              <div>
                <h3 id="room-modal-title">
                  {roomModal === "create"
                    ? "Thêm phòng mới"
                    : `Cập nhật phòng ${editingRoom?.building} - ${editingRoom?.number}`}
                </h3>
                <p>Thiết lập sức chứa, giá phòng và trạng thái sử dụng.</p>
              </div>
              <button
                type="button"
                className="bl-icon-btn"
                onClick={() => setRoomModal(null)}
                aria-label="Đóng"
              >
                <X size={18} />
              </button>
            </div>

            <form className="rm-modal-form" onSubmit={handleSaveRoom}>
              {roomModal === "create" && (
                <div className="rm-form-grid">
                  <div className="bl-field">
                    <label htmlFor="room-building">Tòa nhà</label>
                    <select
                      id="room-building"
                      value={formBuildingId}
                      onChange={(event) => setFormBuildingId(event.target.value)}
                      required
                    >
                      <option value="">-- Chọn tòa nhà --</option>
                      {buildings.map((b) => (
                        <option key={b.id} value={b.id}>
                          {b.name}
                        </option>
                      ))}
                    </select>
                  </div>
                  <div className="bl-field">
                    <label htmlFor="room-number">Số phòng</label>
                    <input
                      id="room-number"
                      value={formNumber}
                      onChange={(event) => setFormNumber(event.target.value)}
                      placeholder="Ví dụ A201"
                      required
                    />
                  </div>
                </div>
              )}

              <div className="rm-form-grid">
                <div className="bl-field">
                  <label htmlFor="room-capacity">Sức chứa (giường)</label>
                  <input
                    id="room-capacity"
                    type="number"
                    min={1}
                    value={formCapacity}
                    onChange={(event) => setFormCapacity(event.target.value)}
                    required
                  />
                </div>
                <div className="bl-field">
                  <label htmlFor="room-price">Giá mỗi tháng (VND)</label>
                  <input
                    id="room-price"
                    type="number"
                    min={0}
                    step={10000}
                    value={formPrice}
                    onChange={(event) => setFormPrice(event.target.value)}
                    required
                  />
                </div>
              </div>

              {roomModal === "edit" && (
                <div className="bl-field">
                  <label htmlFor="room-status">Trạng thái phòng</label>
                  <select
                    id="room-status"
                    value={formStatus}
                    onChange={(event) => setFormStatus(event.target.value)}
                  >
                    <option value="Available">Đang mở (Available)</option>
                    <option value="Maintenance">Đang bảo trì (Maintenance)</option>
                  </select>
                </div>
              )}

              {roomFormError && (
                <div className="data-error" role="alert">
                  {roomFormError}
                </div>
              )}

              <div className="bl-modal-foot">
                <button type="button" className="bl-btn bl-btn-ghost" onClick={() => setRoomModal(null)}>
                  Hủy
                </button>
                <button type="submit" className="bl-btn bl-btn-primary" disabled={savingRoom}>
                  {savingRoom ? "Đang lưu..." : roomModal === "create" ? "Tạo phòng" : "Lưu thay đổi"}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Modal xếp phòng */}
      {assignOpen && (
        <div className="modal-overlay" role="dialog" aria-modal="true" aria-labelledby="assign-modal-title">
          <div className="bl-modal">
            <div className="bl-modal-head">
              <div>
                <h3 id="assign-modal-title">Xếp phòng cho sinh viên</h3>
                <p>Hệ thống tự động kiểm tra sức chứa phòng và hợp đồng hiệu lực.</p>
              </div>
              <button
                type="button"
                className="bl-icon-btn"
                onClick={() => setAssignOpen(false)}
                aria-label="Đóng"
              >
                <X size={18} />
              </button>
            </div>

            <form className="rm-modal-form" onSubmit={handleAssignSubmit}>
              <div className="bl-field">
                <label htmlFor="assign-student">Sinh viên</label>
                <select
                  id="assign-student"
                  value={assignStudentId}
                  onChange={(event) => setAssignStudentId(event.target.value)}
                  required
                >
                  <option value="">-- Chọn sinh viên --</option>
                  {students.map((student) => (
                    <option key={student.id} value={student.id}>
                      {student.studentCode} - {student.fullName}
                      {activeStudentIds.has(student.id) ? " (đã có hợp đồng)" : ""}
                    </option>
                  ))}
                </select>
              </div>

              <div className="bl-field">
                <label htmlFor="assign-room">Phòng</label>
                <select
                  id="assign-room"
                  value={assignRoomId}
                  onChange={(event) => setAssignRoomId(event.target.value)}
                  required
                >
                  <option value="">-- Chọn phòng --</option>
                  {selectableRoomsForAssign.map((room) => (
                    <option key={room.id} value={room.id}>
                      {room.building} - {room.number} ({room.occupied}/{room.capacity} chỗ
                      {room.status === "Maintenance" ? ", đang bảo trì" : ""})
                    </option>
                  ))}
                </select>
              </div>

              <div className="rm-form-grid">
                <div className="bl-field">
                  <label htmlFor="assign-start">Ngày bắt đầu</label>
                  <input
                    id="assign-start"
                    type="date"
                    value={assignStartDate}
                    onChange={(event) => setAssignStartDate(event.target.value)}
                    required
                  />
                </div>
                <div className="bl-field">
                  <label htmlFor="assign-end">Ngày kết thúc</label>
                  <input
                    id="assign-end"
                    type="date"
                    value={assignEndDate}
                    onChange={(event) => setAssignEndDate(event.target.value)}
                    required
                  />
                </div>
              </div>

              {assignError && (
                <div className="data-error" role="alert">
                  {assignError}
                </div>
              )}

              <div className="bl-modal-foot">
                <button type="button" className="bl-btn bl-btn-ghost" onClick={() => setAssignOpen(false)}>
                  Hủy
                </button>
                <button type="submit" className="bl-btn bl-btn-primary" disabled={assigning}>
                  {assigning ? "Đang xếp phòng..." : "Xác nhận xếp phòng"}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Modal chuyển phòng */}
      {transferOpen && (
        <div className="modal-overlay" role="dialog" aria-modal="true" aria-labelledby="transfer-modal-title">
          <div className="bl-modal">
            <div className="bl-modal-head">
              <div>
                <h3 id="transfer-modal-title">Chuyển phòng cho sinh viên</h3>
                <p>Trả lại chỗ ở phòng cũ và chuyển hợp đồng sang phòng mới còn chỗ trống.</p>
              </div>
              <button
                type="button"
                className="bl-icon-btn"
                onClick={() => setTransferOpen(false)}
                aria-label="Đóng"
              >
                <X size={18} />
              </button>
            </div>

            <form className="rm-modal-form" onSubmit={handleTransferSubmit}>
              <div className="bl-field">
                <label htmlFor="transfer-contract">Sinh viên đang lưu trú</label>
                <select
                  id="transfer-contract"
                  value={transferContractId}
                  onChange={(event) => {
                    const nextId = event.target.value;
                    setTransferContractId(nextId);
                    const nextContract = activeContracts.find((c) => c.id === nextId);
                    if (nextContract && nextContract.roomId === transferTargetRoomId) {
                      setTransferTargetRoomId("");
                    }
                  }}
                  required
                >
                  <option value="">-- Chọn sinh viên --</option>
                  {activeContracts.map((contract) => (
                    <option key={contract.id} value={contract.id}>
                      {contract.studentCode} - {contract.studentName} (hiện ở {contract.building} - {contract.roomNumber})
                    </option>
                  ))}
                </select>
              </div>

              <div className="bl-field">
                <label htmlFor="transfer-target-room">Phòng đích</label>
                <select
                  id="transfer-target-room"
                  value={transferTargetRoomId}
                  onChange={(event) => setTransferTargetRoomId(event.target.value)}
                  required
                >
                  <option value="">-- Chọn phòng mới --</option>
                  {transferRoomChoices.map((room) => (
                    <option key={room.id} value={room.id}>
                      {room.building} - {room.number} ({room.occupied}/{room.capacity} chỗ
                      {room.status === "Maintenance" ? ", đang bảo trì" : ""})
                    </option>
                  ))}
                </select>
              </div>

              {transferError && (
                <div className="data-error" role="alert">
                  {transferError}
                </div>
              )}

              <div className="bl-modal-foot">
                <button type="button" className="bl-btn bl-btn-ghost" onClick={() => setTransferOpen(false)}>
                  Hủy
                </button>
                <button type="submit" className="bl-btn bl-btn-primary" disabled={transferring}>
                  {transferring ? "Đang chuyển..." : "Xác nhận chuyển phòng"}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Modal danh sách sinh viên đang ở trong phòng */}
      {residentsRoom && (
        <div className="modal-overlay" role="dialog" aria-modal="true" aria-labelledby="residents-modal-title">
          <div className="bl-modal">
            <div className="bl-modal-head">
              <div>
                <h3 id="residents-modal-title">
                  Sinh viên phòng {residentsRoom.building} - {residentsRoom.number}
                </h3>
                <p>
                  Đang ở {residentsRoom.occupied}/{residentsRoom.capacity} giường
                </p>
              </div>
              <button
                type="button"
                className="bl-icon-btn"
                onClick={() => setResidentsRoom(null)}
                aria-label="Đóng"
              >
                <X size={18} />
              </button>
            </div>

            {residentsLoading && <div className="loading-line">Đang tải danh sách sinh viên...</div>}
            {residentsError && (
              <div className="data-error" role="alert">
                {residentsError}
              </div>
            )}

            {!residentsLoading && !residentsError && residents.length === 0 && (
              <div className="empty-table">Phòng hiện chưa có sinh viên nào.</div>
            )}

            {residents.length > 0 && (
              <div className="rm-resident-list">
                {residents.map((resident) => (
                  <div key={resident.contractId} className="rm-resident-item">
                    <div>
                      <strong>
                        {resident.studentCode} – {resident.fullName}
                      </strong>
                      <div className="rm-resident-meta">
                        Hợp đồng: {resident.startDate} → {resident.endDate}
                      </div>
                    </div>
                    <button
                      type="button"
                      className="bl-btn bl-btn-small"
                      onClick={() => openTransferModal(resident.contractId)}
                    >
                      Chuyển phòng
                    </button>
                  </div>
                ))}
              </div>
            )}

            <div className="bl-modal-foot">
              <button type="button" className="bl-btn bl-btn-ghost" onClick={() => setResidentsRoom(null)}>
                Đóng
              </button>
            </div>
          </div>
        </div>
      )}
    </section>
  );
}
