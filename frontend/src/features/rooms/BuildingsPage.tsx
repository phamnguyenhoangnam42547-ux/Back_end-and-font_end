import { useEffect, useState } from "react";
import { Building2, Pencil, Plus, X } from "lucide-react";
import {
  createBuilding,
  getBuildings,
  getErrorMessage,
  getRooms,
  updateBuilding,
  type Building,
  type Room,
} from "../../services/api";
import "../billing/billing.css";
import "./rooms.css";

interface BuildingsPageProps {
  isAdmin: boolean;
  onChanged?: () => void;
}

/** Quản lý tòa nhà ký túc xá: xem danh sách, thống kê phòng/sức chứa, thêm và sửa tòa nhà (Admin). */
export default function BuildingsPage({ isAdmin, onChanged }: BuildingsPageProps) {
  const [buildings, setBuildings] = useState<Building[]>([]);
  const [rooms, setRooms] = useState<Room[]>([]);
  const [reloadTick, setReloadTick] = useState(0);
  const [settledTick, setSettledTick] = useState<number | null>(null);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const loading = settledTick !== reloadTick;

  const [modalMode, setModalMode] = useState<"create" | "edit" | null>(null);
  const [editing, setEditing] = useState<Building | null>(null);
  const [name, setName] = useState("");
  const [address, setAddress] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [formError, setFormError] = useState("");

  useEffect(() => {
    let cancelled = false;
    Promise.all([getBuildings(), getRooms()])
      .then(([bList, rList]) => {
        if (cancelled) return;
        setBuildings(bList);
        setRooms(rList);
        setError("");
      })
      .catch((err: unknown) => {
        if (!cancelled) setError(getErrorMessage(err, "Không thể tải danh sách tòa nhà."));
      })
      .finally(() => {
        if (!cancelled) setSettledTick(reloadTick);
      });
    return () => {
      cancelled = true;
    };
  }, [reloadTick]);

  const openCreate = () => {
    setModalMode("create");
    setEditing(null);
    setName("");
    setAddress("");
    setFormError("");
  };

  const openEdit = (building: Building) => {
    setModalMode("edit");
    setEditing(building);
    setName(building.name);
    setAddress(building.address ?? "");
    setFormError("");
  };

  const closeModal = () => {
    setModalMode(null);
    setEditing(null);
    setFormError("");
  };

  const handleSubmit = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setFormError("");
    if (!name.trim()) {
      setFormError("Vui lòng nhập tên tòa nhà.");
      return;
    }

    try {
      setSubmitting(true);
      if (modalMode === "create") {
        await createBuilding({ name: name.trim(), address: address.trim() || null });
        setMessage(`Đã thêm tòa nhà ${name.trim()}.`);
      } else if (editing) {
        await updateBuilding(editing.id, { name: name.trim(), address: address.trim() || null });
        setMessage(`Đã cập nhật tòa nhà ${name.trim()}.`);
      }
      closeModal();
      setReloadTick((v) => v + 1);
      onChanged?.();
    } catch (err: unknown) {
      setFormError(getErrorMessage(err, "Không thể lưu thông tin tòa nhà."));
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <section className="content-card table-card">
      <div className="card-heading">
        <div>
          <h3>Quản lý tòa nhà</h3>
          <p>{buildings.length} tòa nhà trong ký túc xá</p>
        </div>
        {isAdmin && (
          <button type="button" className="bl-btn bl-btn-primary" onClick={openCreate}>
            <Plus size={16} style={{ verticalAlign: "middle", marginRight: 6 }} />
            Thêm tòa nhà
          </button>
        )}
      </div>

      {message && <div className="bl-success">{message}</div>}
      {error && (
        <div className="data-error" role="alert">
          {error}
        </div>
      )}
      {loading && <div className="loading-line">Đang tải danh sách tòa nhà...</div>}

      {!loading && buildings.length === 0 ? (
        <div className="empty-table">Chưa có tòa nhà nào.</div>
      ) : (
        <div className="table-scroll">
          <table>
            <thead>
              <tr>
                <th>Tòa nhà</th>
                <th>Địa chỉ</th>
                <th>Số phòng</th>
                <th>Sức chứa</th>
                {isAdmin && <th>Thao tác</th>}
              </tr>
            </thead>
            <tbody>
              {buildings.map((building) => {
                const buildingRooms = rooms.filter((room) => room.building === building.name);
                const capacity = buildingRooms.reduce((sum, room) => sum + room.capacity, 0);
                const occupied = buildingRooms.reduce((sum, room) => sum + room.occupied, 0);

                return (
                  <tr key={building.id}>
                    <td>
                      <Building2 size={15} style={{ verticalAlign: "middle", marginRight: 8 }} />
                      <strong>{building.name}</strong>
                    </td>
                    <td>{building.address || "—"}</td>
                    <td>{buildingRooms.length} phòng</td>
                    <td>
                      <strong>{occupied}</strong>/{capacity} chỗ
                    </td>
                    {isAdmin && (
                      <td>
                        <button
                          type="button"
                          className="bl-btn bl-btn-small"
                          aria-label={`Sửa tòa nhà ${building.name}`}
                          onClick={() => openEdit(building)}
                        >
                          <Pencil size={14} style={{ verticalAlign: "middle", marginRight: 4 }} />
                          Sửa
                        </button>
                      </td>
                    )}
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}

      {modalMode && (
        <div className="modal-overlay" role="dialog" aria-modal="true" aria-labelledby="building-modal-title">
          <div className="bl-modal">
            <div className="bl-modal-head">
              <div>
                <h3 id="building-modal-title">
                  {modalMode === "create" ? "Thêm tòa nhà mới" : `Cập nhật ${editing?.name}`}
                </h3>
                <p>Nhập tên và vị trí/địa chỉ của khu nhà ký túc xá.</p>
              </div>
              <button type="button" className="bl-icon-btn" onClick={closeModal} aria-label="Đóng">
                <X size={18} />
              </button>
            </div>

            <form className="rm-modal-form" onSubmit={handleSubmit}>
              <div className="bl-field">
                <label htmlFor="building-name">Tên tòa nhà</label>
                <input
                  id="building-name"
                  value={name}
                  onChange={(event) => setName(event.target.value)}
                  placeholder="Ví dụ: Khu C"
                  required
                />
              </div>

              <div className="bl-field">
                <label htmlFor="building-address">Địa chỉ / Mô tả</label>
                <input
                  id="building-address"
                  value={address}
                  onChange={(event) => setAddress(event.target.value)}
                  placeholder="Ví dụ: Khu nội trú phía Đông"
                />
              </div>

              {formError && (
                <div className="data-error" role="alert">
                  {formError}
                </div>
              )}

              <div className="bl-modal-foot">
                <button type="button" className="bl-btn bl-btn-ghost" onClick={closeModal}>
                  Hủy
                </button>
                <button type="submit" className="bl-btn bl-btn-primary" disabled={submitting}>
                  {submitting ? "Đang lưu..." : modalMode === "create" ? "Tạo tòa nhà" : "Lưu thay đổi"}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </section>
  );
}
