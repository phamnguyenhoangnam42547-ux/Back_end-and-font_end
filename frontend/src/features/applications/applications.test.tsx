import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import {
  approveApplication,
  cancelApplication,
  getApplications,
  getMyApplications,
  getMyContracts,
  getRooms,
  rejectApplication,
  submitApplication,
  type Contract,
  type DormApplication,
  type Room,
} from "../../services/api";
import ApplicationsPage from "./ApplicationsPage";
import MyApplicationsPage from "./MyApplicationsPage";

vi.mock("../../services/api", async (importOriginal) => {
  const actual = await importOriginal<typeof import("../../services/api")>();
  return {
    ...actual,
    approveApplication: vi.fn(),
    cancelApplication: vi.fn(),
    getApplications: vi.fn(),
    getMyApplications: vi.fn(),
    getMyContracts: vi.fn(),
    getRooms: vi.fn(),
    rejectApplication: vi.fn(),
    submitApplication: vi.fn(),
  };
});

const pending: DormApplication = {
  id: "a-1",
  studentId: "s-3",
  studentCode: "SV003",
  studentName: "Le Van Cuong",
  startDate: "2099-01-04",
  endDate: "2099-06-04",
  preferredRoomType: "Phòng 4 người",
  note: null,
  status: "Pending",
  rejectReason: null,
  submittedAtUtc: "2026-12-19T03:00:00Z",
  reviewedAtUtc: null,
};

const room: Room = {
  id: "r-1",
  building: "Block A",
  number: "A102",
  capacity: 4,
  occupied: 1,
  monthlyPrice: 300_000,
  status: "Available",
};

const contract: Contract = {
  id: "c-1",
  contractNumber: "HD-2026-0003",
  studentId: "s-3",
  studentCode: "SV003",
  studentName: "Le Van Cuong",
  roomId: "r-1",
  building: "Block A",
  roomNumber: "A102",
  startDate: "2099-01-04",
  endDate: "2099-06-04",
  status: "Active",
  terminatedOn: null,
};

const apiError = (detail: string) =>
  Object.assign(new Error("409"), { isAxiosError: true, response: { data: { detail } } });

beforeEach(() => {
  vi.resetAllMocks();
  vi.mocked(getMyApplications).mockResolvedValue([]);
  vi.mocked(getMyContracts).mockResolvedValue([]);
  vi.mocked(getApplications).mockResolvedValue([pending]);
  vi.mocked(getRooms).mockResolvedValue([room]);
});

describe("Student application page", () => {
  it("submits the chosen term and then hides the form while pending", async () => {
    vi.mocked(submitApplication).mockResolvedValue(pending);
    const user = userEvent.setup();
    render(<MyApplicationsPage />);

    await user.selectOptions(await screen.findByLabelText("Thời hạn"), "TwoYears");
    vi.mocked(getMyApplications).mockResolvedValue([pending]);
    await user.click(screen.getByRole("button", { name: "Nộp đơn" }));

    expect(await screen.findByText(/đã có một đơn đang chờ duyệt/)).toBeInTheDocument();
    expect(screen.getByRole("status")).toHaveTextContent("Đã nộp đơn");
    expect(submitApplication).toHaveBeenCalledWith(
      expect.objectContaining({ term: "TwoYears", preferredRoomType: null, note: null })
    );
    expect(screen.queryByRole("button", { name: "Nộp đơn" })).not.toBeInTheDocument();
  });

  it("explains that an active contract must be renewed instead", async () => {
    vi.mocked(getMyContracts).mockResolvedValue([contract]);
    render(<MyApplicationsPage />);

    expect(await screen.findByText(/đang có hợp đồng HD-2026-0003/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Nộp đơn" })).not.toBeInTheDocument();
  });

  it("cancels a pending application and shows the reject reason of old ones", async () => {
    vi.mocked(getMyApplications).mockResolvedValue([
      pending,
      { ...pending, id: "a-0", status: "Rejected", rejectReason: "Thiếu giấy tờ" },
    ]);
    const user = userEvent.setup();
    render(<MyApplicationsPage />);

    expect(await screen.findByText("Lý do: Thiếu giấy tờ")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Hủy đơn" }));
    expect(cancelApplication).toHaveBeenCalledWith("a-1");
  });
});

describe("Staff review page", () => {
  const openReview = async () => {
    const user = userEvent.setup();
    const onChanged = vi.fn();
    render(<ApplicationsPage onChanged={onChanged} />);
    await user.click(await screen.findByRole("button", { name: "Xét duyệt đơn của Le Van Cuong" }));
    return { user, onChanged, dialog: within(screen.getByRole("dialog")) };
  };

  it("approves only after a room is chosen and offers the new contract", async () => {
    vi.mocked(approveApplication).mockResolvedValue(contract);
    const { user, onChanged, dialog } = await openReview();

    const approve = dialog.getByRole("button", { name: "Duyệt và tạo hợp đồng" });
    expect(approve).toBeDisabled();
    await dialog.findByRole("option", { name: /A102/ });
    await user.selectOptions(dialog.getByLabelText("Xếp vào phòng"), "r-1");
    await user.click(approve);

    expect(approveApplication).toHaveBeenCalledWith("a-1", "r-1");
    expect(await screen.findByRole("status")).toHaveTextContent("Đã duyệt đơn của Le Van Cuong");
    expect(screen.getByRole("button", { name: "Xem và in hợp đồng" })).toBeInTheDocument();
    expect(onChanged).toHaveBeenCalledOnce();
  });

  it("keeps the dialog open and reloads rooms when the room has just filled up", async () => {
    vi.mocked(approveApplication).mockRejectedValue(apiError("Room A102 is full (4/4)."));
    const { user, dialog } = await openReview();
    await dialog.findByRole("option", { name: /A102/ });
    await user.selectOptions(dialog.getByLabelText("Xếp vào phòng"), "r-1");
    await user.click(dialog.getByRole("button", { name: "Duyệt và tạo hợp đồng" }));

    expect(await dialog.findByRole("alert")).toHaveTextContent("Room A102 is full");
    expect(getRooms).toHaveBeenCalledTimes(2);
    expect(dialog.getByRole("button", { name: "Duyệt và tạo hợp đồng" })).toBeDisabled();
  });

  it("requires a reason before rejecting", async () => {
    const { user, dialog } = await openReview();
    await user.click(dialog.getByRole("button", { name: "Từ chối đơn" }));

    const confirm = dialog.getByRole("button", { name: "Xác nhận từ chối" });
    await user.type(dialog.getByLabelText("Lý do từ chối"), "abc ");
    expect(confirm).toBeDisabled();
    await user.clear(dialog.getByLabelText("Lý do từ chối"));
    await user.type(dialog.getByLabelText("Lý do từ chối"), "Thiếu giấy tờ");
    await user.click(confirm);

    expect(rejectApplication).toHaveBeenCalledWith("a-1", "Thiếu giấy tờ");
  });
});
