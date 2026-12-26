import { useCallback, useEffect, useState } from "react";
import { Plus, Pencil, X } from "lucide-react";
import {
  createStudent,
  getErrorMessage,
  getStudents,
  updateStudent,
  type Student,
} from "../../services/api";
import "../billing/billing.css";
import "../rooms/rooms.css";

interface StudentsPageProps {
  onChanged?: () => void;
}

/** Quản lý sinh viên: danh sách, tìm kiếm, thêm sinh viên mới và cập nhật thông tin. */
export default function StudentsPage({ onChanged }: StudentsPageProps) {
  const [students, setStudents] = useState<Student[]>([]);
  const [search, setSearch] = useState("");
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");

  const [modalMode, setModalMode] = useState<"create" | "edit" | null>(null);
  const [editing, setEditing] = useState<Student | null>(null);
  const [studentCode, setStudentCode] = useState("");
  const [fullName, setFullName] = useState("");
  const [email, setEmail] = useState("");
  const [phone, setPhone] = useState("");
  const [password, setPassword] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [formError, setFormError] = useState("");

  const loadStudents = useCallback(async (keyword?: string) => {
    setLoading(true);
    try {
      const data = await getStudents(keyword?.trim() || undefined);
      setStudents(data);
      setError("");
    } catch (err: unknown) {
      setError(getErrorMessage(err, "Không thể tải danh sách sinh viên."));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    const timer = window.setTimeout(() => {
      void loadStudents(search);
    }, 150);
    return () => window.clearTimeout(timer);
  }, [search, loadStudents]);

  const openCreate = () => {
    setModalMode("create");
    setEditing(null);
    setStudentCode("");
    setFullName("");
    setEmail("");
    setPhone("");
    setPassword("");
    setFormError("");
  };

  const openEdit = (student: Student) => {
    setModalMode("edit");
    setEditing(student);
    setStudentCode(student.studentCode);
    setFullName(student.fullName);
    setEmail(student.email ?? "");
    setPhone(student.phone ?? "");
    setPassword("");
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

    if (!fullName.trim()) {
      setFormError("Vui lòng nhập họ và tên sinh viên.");
      return;
    }

    if (modalMode === "create") {
      if (!studentCode.trim()) {
        setFormError("Vui lòng nhập mã sinh viên.");
        return;
      }
      if (password.length < 6) {
        setFormError("Mật khẩu phải có ít nhất 6 ký tự.");
        return;
      }
    }

    try {
      setSubmitting(true);
      if (modalMode === "create") {
        await createStudent({
          studentCode: studentCode.trim(),
          fullName: fullName.trim(),
          email: email.trim() || null,
          phone: phone.trim() || null,
          password,
        });
        setMessage(`Đã thêm sinh viên ${studentCode.trim()} thành công.`);
      } else if (editing) {
        await updateStudent(editing.id, {
          fullName: fullName.trim(),
          email: email.trim() || null,
          phone: phone.trim() || null,
        });
        setMessage(`Đã cập nhật thông tin sinh viên ${editing.studentCode}.`);
      }
      closeModal();
      await loadStudents(search);
      onChanged?.();
    } catch (err: unknown) {
      setFormError(getErrorMessage(err, "Không thể lưu thông tin sinh viên."));
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <section className="content-card table-card">
      <div className="card-heading">
        <div>
          <h3>Quản lý sinh viên</h3>
          <p>{students.length} sinh viên trong hệ thống</p>
        </div>
        <button type="button" className="bl-btn bl-btn-primary" onClick={openCreate}>
          <Plus size={16} style={{ verticalAlign: "middle", marginRight: 6 }} />
          Thêm sinh viên
        </button>
      </div>

      <input
        className="table-search"
        aria-label="Tìm sinh viên"
        value={search}
        onChange={(event) => setSearch(event.target.value)}
        placeholder="Tìm theo mã sinh viên hoặc họ tên..."
      />

      {message && <div className="bl-success">{message}</div>}
      {error && (
        <div className="data-error" role="alert">
          {error}
        </div>
      )}
      {loading && <div className="loading-line">Đang tải danh sách sinh viên...</div>}

      {!loading && students.length === 0 ? (
        <div className="empty-table">Không tìm thấy sinh viên nào.</div>
      ) : (
        <div className="table-scroll">
          <table>
            <thead>
              <tr>
                <th>Mã sinh viên</th>
                <th>Họ và tên</th>
                <th>Phòng đang ở</th>
                <th>Email</th>
                <th>Số điện thoại</th>
                <th>Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {students.map((student) => (
                <tr key={student.id}>
                  <td>
                    <strong>{student.studentCode}</strong>
                  </td>
                  <td>{student.fullName}</td>
                  <td>
                    {student.roomNumber ? (
                      <>
                        <span
                          className={
                            student.contractStatus === "Active"
                              ? "status-pill"
                              : "status-pill warning"
                          }
                        >
                          {student.building
                            ? `${student.building} - ${student.roomNumber}`
                            : student.roomNumber}
                        </span>
                        {student.contractStatus && student.contractStatus !== "Active" && (
                          <div className="muted-text" style={{ fontSize: 12, marginTop: 2 }}>
                            Chờ xác nhận
                          </div>
                        )}
                      </>
                    ) : (
                      <span className="muted-text">Chưa xếp phòng</span>
                    )}
                  </td>
                  <td>{student.email || "—"}</td>
                  <td>{student.phone || "—"}</td>
                  <td>
                    <button
                      type="button"
                      className="bl-btn bl-btn-small"
                      aria-label={`Sửa sinh viên ${student.studentCode}`}
                      onClick={() => openEdit(student)}
                    >
                      <Pencil size={14} style={{ verticalAlign: "middle", marginRight: 4 }} />
                      Sửa
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {modalMode && (
        <div className="modal-overlay" role="dialog" aria-modal="true" aria-labelledby="student-modal-title">
          <div className="bl-modal">
            <div className="bl-modal-head">
              <div>
                <h3 id="student-modal-title">
                  {modalMode === "create" ? "Thêm sinh viên mới" : `Cập nhật sinh viên ${editing?.studentCode}`}
                </h3>
                <p>
                  {modalMode === "create"
                    ? "Tài khoản đăng nhập của sinh viên sẽ dùng tên đăng nhập là mã sinh viên."
                    : "Chỉnh sửa thông tin liên hệ của sinh viên."}
                </p>
              </div>
              <button type="button" className="bl-icon-btn" onClick={closeModal} aria-label="Đóng">
                <X size={18} />
              </button>
            </div>

            <form className="rm-modal-form" onSubmit={handleSubmit}>
              <div className="rm-form-grid">
                <div className="bl-field">
                  <label htmlFor="student-code">Mã sinh viên</label>
                  <input
                    id="student-code"
                    value={studentCode}
                    onChange={(event) => setStudentCode(event.target.value)}
                    disabled={modalMode === "edit"}
                    placeholder="Ví dụ SV004"
                    required
                  />
                </div>
                <div className="bl-field">
                  <label htmlFor="student-fullname">Họ và tên</label>
                  <input
                    id="student-fullname"
                    value={fullName}
                    onChange={(event) => setFullName(event.target.value)}
                    placeholder="Nguyễn Văn A"
                    required
                  />
                </div>
              </div>

              <div className="rm-form-grid">
                <div className="bl-field">
                  <label htmlFor="student-email">Email</label>
                  <input
                    id="student-email"
                    type="email"
                    value={email}
                    onChange={(event) => setEmail(event.target.value)}
                    placeholder="sv@dthu.edu.vn"
                  />
                </div>
                <div className="bl-field">
                  <label htmlFor="student-phone">Số điện thoại</label>
                  <input
                    id="student-phone"
                    value={phone}
                    onChange={(event) => setPhone(event.target.value)}
                    placeholder="0901234567"
                  />
                </div>
              </div>

              {modalMode === "create" && (
                <div className="bl-field">
                  <label htmlFor="student-password">Mật khẩu khởi tạo</label>
                  <input
                    id="student-password"
                    type="password"
                    value={password}
                    onChange={(event) => setPassword(event.target.value)}
                    placeholder="Ít nhất 6 ký tự"
                    required
                  />
                </div>
              )}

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
                  {submitting ? "Đang lưu..." : modalMode === "create" ? "Tạo sinh viên" : "Lưu thay đổi"}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </section>
  );
}
