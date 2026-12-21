import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import {
  createStudent,
  getContractQrBlob,
  getMyQr,
  getStudents,
  scanGate,
  updateStudent,
  type Student,
} from "../../services/api";
import StudentsPage from "../students/StudentsPage";
import MyQrPage from "./MyQrPage";
import GateScannerPanel from "./GateScannerPage";

vi.mock("../../services/api", async (importOriginal) => {
  const actual = await importOriginal<typeof import("../../services/api")>();
  return {
    ...actual,
    getStudents: vi.fn(),
    createStudent: vi.fn(),
    updateStudent: vi.fn(),
    getMyQr: vi.fn(),
    getContractQrBlob: vi.fn(),
    scanGate: vi.fn(),
  };
});

const studentList: Student[] = [
  { id: "s-1", studentCode: "SV001", fullName: "Nguyen Van An", email: "an@dthu.edu.vn", phone: "0901" },
];

describe("Students and Gate QR UI", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.mocked(getStudents).mockResolvedValue(studentList);
    if (!URL.createObjectURL) {
      URL.createObjectURL = vi.fn(() => "blob:mock-qr");
    } else {
      vi.spyOn(URL, "createObjectURL").mockReturnValue("blob:mock-qr");
    }
    if (!URL.revokeObjectURL) {
      URL.revokeObjectURL = vi.fn();
    } else {
      vi.spyOn(URL, "revokeObjectURL").mockImplementation(() => {});
    }
  });

  it("creates and updates a student in StudentsPage", async () => {
    vi.mocked(createStudent).mockResolvedValue({
      id: "s-2",
      studentCode: "SV002",
      fullName: "Le Thi Mai",
      email: "mai@dthu.edu.vn",
      phone: "0902",
    });
    vi.mocked(updateStudent).mockResolvedValue({
      ...studentList[0],
      fullName: "Nguyen Van An Updated",
    });

    const user = userEvent.setup();
    render(<StudentsPage />);
    await screen.findByText("Nguyen Van An");

    await user.click(screen.getByRole("button", { name: "Thêm sinh viên" }));
    const createDialog = await screen.findByRole("dialog");
    await user.type(within(createDialog).getByLabelText("Mã sinh viên"), "SV002");
    await user.type(within(createDialog).getByLabelText("Họ và tên"), "Le Thi Mai");
    await user.type(within(createDialog).getByLabelText("Mật khẩu khởi tạo"), "Student@123");
    await user.click(within(createDialog).getByRole("button", { name: "Tạo sinh viên" }));

    await waitFor(() =>
      expect(createStudent).toHaveBeenCalledWith(
        expect.objectContaining({ studentCode: "SV002", fullName: "Le Thi Mai" })
      )
    );

    await user.click(screen.getByRole("button", { name: "Sửa sinh viên SV001" }));
    const editDialog = await screen.findByRole("dialog");
    const nameInput = within(editDialog).getByLabelText("Họ và tên");
    await user.clear(nameInput);
    await user.type(nameInput, "Nguyen Van An Updated");
    await user.click(within(editDialog).getByRole("button", { name: "Lưu thay đổi" }));

    await waitFor(() =>
      expect(updateStudent).toHaveBeenCalledWith(
        "s-1",
        expect.objectContaining({ fullName: "Nguyen Van An Updated" })
      )
    );
  });

  it("renders the student's active QR code and contract metadata in MyQrPage", async () => {
    vi.mocked(getMyQr).mockResolvedValue({
      contractId: "c-1",
      studentCode: "SV001",
      studentName: "Nguyen Van An",
      building: "Block A",
      roomNumber: "A101",
      startDate: "2026-11-01",
      endDate: "2027-05-01",
      token: "signed.qr.token",
      expiresAtUtc: "2027-05-01T16:59:59Z",
      isRevoked: false,
    });
    vi.mocked(getContractQrBlob).mockResolvedValue(new Blob(["png"], { type: "image/png" }));

    render(<MyQrPage />);

    expect(await screen.findByText(/Nguyen Van An \(SV001\)/)).toBeInTheDocument();
    expect(screen.getByText("Block A - A101")).toBeInTheDocument();
    expect(screen.getByText("signed.qr.token")).toBeInTheDocument();
    expect(screen.getByAltText("Mã QR của SV001")).toHaveAttribute("src", "blob:mock-qr");
  });

  it("validates a QR token at the gate and displays granted/denied results", async () => {
    vi.mocked(scanGate)
      .mockResolvedValueOnce({
        granted: true,
        reason: "Access granted.",
        studentCode: "SV001",
        studentName: "Nguyen Van An",
        room: "Block A-A101",
      })
      .mockResolvedValueOnce({
        granted: false,
        reason: "QR code has expired.",
        studentCode: null,
        studentName: null,
        room: null,
      });

    const onScanned = vi.fn();
    const user = userEvent.setup();
    render(<GateScannerPanel onScanned={onScanned} />);

    const input = screen.getByLabelText("Mã QR (token)");
    await user.type(input, "valid.token");
    await user.click(screen.getByRole("button", { name: "Kiểm tra QR" }));

    expect(await screen.findByText(/CHO VÀO CỔNG/)).toBeInTheDocument();
    expect(screen.getByText(/Block A-A101/)).toBeInTheDocument();
    expect(onScanned).toHaveBeenCalledTimes(1);

    await user.clear(input);
    await user.type(input, "expired.token");
    await user.click(screen.getByRole("button", { name: "Kiểm tra QR" }));

    expect(await screen.findByText(/TỪ CHỐI RA VÀO/)).toBeInTheDocument();
    expect(screen.getByText(/QR code has expired\./)).toBeInTheDocument();
  });
});
