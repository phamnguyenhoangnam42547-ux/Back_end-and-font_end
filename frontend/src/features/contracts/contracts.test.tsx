import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import {
  getContractDocument,
  getContractHistory,
  getMyContracts,
  renewContract,
  staffConfirmContract,
  studentConfirmContract,
  studentRejectContract,
  terminateContract,
  type Contract,
  type ContractDocument,
} from "../../services/api";
import ContractActions from "./ContractActions";
import ContractHistory from "./ContractHistory";
import MyContractsPage from "./MyContractsPage";
import { addYears, durationLabel, longDate } from "./format";

vi.mock("../../services/api", async (importOriginal) => {
  const actual = await importOriginal<typeof import("../../services/api")>();
  return {
    ...actual,
    getMyContracts: vi.fn(),
    getContractDocument: vi.fn(),
    getContractHistory: vi.fn(),
    renewContract: vi.fn(),
    terminateContract: vi.fn(),
    staffConfirmContract: vi.fn(),
    studentConfirmContract: vi.fn(),
    studentRejectContract: vi.fn(),
  };
});

const contract: Contract = {
  id: "c-1",
  contractNumber: "HD-2026-0003",
  studentId: "s-1",
  studentCode: "SV003",
  studentName: "Le Van Cuong",
  roomId: "r-1",
  building: "Block A",
  roomNumber: "A102",
  startDate: "2027-01-04",
  endDate: "2027-06-04",
  status: "Active",
  terminatedOn: null,
  terminationReason: null,
};

const paper: ContractDocument = {
  id: "c-1",
  contractNumber: "HD-2026-0003",
  signedOn: "2026-12-19",
  studentCode: "SV003",
  studentName: "Le Van Cuong",
  studentEmail: null,
  studentPhone: "0900000003",
  building: "Block A",
  buildingAddress: null,
  roomNumber: "A102",
  roomCapacity: 4,
  monthlyPrice: 300_000,
  startDate: "2027-01-04",
  endDate: "2027-06-04",
  durationMonths: 5,
  durationDays: 151,
  status: "Active",
  terminatedOn: null,
  terminationReason: null,
};

const openPaper = async () => {
  const user = userEvent.setup();
  render(<MyContractsPage />);
  await user.click(await screen.findByRole("button", { name: "Xem hợp đồng HD-2026-0003" }));
  return user;
};

describe("Printable contract", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.mocked(getMyContracts).mockResolvedValue([contract]);
    vi.mocked(getContractDocument).mockResolvedValue(paper);
  });

  it("shows number, term and price, and prints", async () => {
    const print = vi.spyOn(window, "print").mockImplementation(() => {});
    const user = await openPaper();

    expect(await screen.findByText("Số: HD-2026-0003")).toBeInTheDocument();
    expect(screen.getByText("5 tháng")).toBeInTheDocument();
    expect(within(screen.getByRole("dialog")).getByText("04/01/2027")).toBeInTheDocument();
    expect(screen.getByText(/300\.000.*\/ người \/ tháng/)).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "In / Lưu PDF" }));
    expect(print).toHaveBeenCalledOnce();
  });

  it("marks a terminated contract with its reason", async () => {
    vi.mocked(getContractDocument).mockResolvedValue({
      ...paper,
      status: "Terminated",
      terminatedOn: "2027-03-01",
      terminationReason: "Moved out",
    });
    await openPaper();

    expect(await screen.findByText(/đã chấm dứt ngày 01\/03\/2027. Lý do: Moved out/)).toBeInTheDocument();
  });

  it("shows an error and disables printing when loading fails", async () => {
    vi.mocked(getContractDocument).mockRejectedValue(new Error("network"));
    await openPaper();

    expect(await screen.findByRole("alert")).toHaveTextContent("Không thể tải hợp đồng.");
    expect(screen.getByRole("button", { name: "In / Lưu PDF" })).toBeDisabled();
  });

  it("formats term and date", () => {
    expect(durationLabel(null, 160)).toBe("160 ngày");
    expect(durationLabel(12, 365)).toBe("1 năm (12 tháng)");
    expect(durationLabel(24, 730)).toBe("2 năm (24 tháng)");
    expect(longDate("2027-01-04")).toBe("ngày 04 tháng 01 năm 2027");
  });
});

describe("Contract history", () => {
  it("shows what happened, who did it, and reloads after a renewal", async () => {
    const created = {
      action: "Created" as const,
      oldEndDate: null,
      endDate: "2027-06-04",
      note: null,
      performedBy: null,
      occurredAtUtc: "2026-12-19T03:00:00Z",
    };
    vi.mocked(getContractHistory).mockResolvedValue([created]);
    const { rerender } = render(<ContractHistory contract={contract} />);
    expect(await screen.findByText("Tạo hợp đồng, kết thúc ngày 04/06/2027")).toBeInTheDocument();
    expect(screen.getByText(/Hệ thống/)).toBeInTheDocument();

    vi.mocked(getContractHistory).mockResolvedValue([
      {
        ...created,
        action: "Renewed",
        oldEndDate: "2027-06-04",
        endDate: "2028-06-04",
        performedBy: "manager",
        occurredAtUtc: "2026-12-20T03:00:00Z",
      },
      created,
    ]);
    rerender(<ContractHistory contract={{ ...contract, endDate: "2028-06-04" }} />);
    expect(await screen.findByText("Gia hạn từ 04/06/2027 đến 04/06/2028")).toBeInTheDocument();
    expect(screen.getByText(/manager/)).toBeInTheDocument();
  });
});

describe("Two-step confirmation", () => {
  const pendingStudent = { ...contract, status: "PendingStudentConfirmation" };
  const pendingStaff = { ...contract, status: "PendingStaffConfirmation" };

  beforeEach(() => {
    vi.resetAllMocks();
  });

  it("lets staff confirm a new contract", async () => {
    const user = userEvent.setup();
    const onChanged = vi.fn();
    vi.mocked(staffConfirmContract).mockResolvedValue({ ...pendingStaff, status: "PendingStudentConfirmation" });
    render(<ContractActions contract={pendingStaff} onChanged={onChanged} isStaff />);

    await user.click(screen.getByRole("button", { name: "Xác nhận hợp đồng" }));

    expect(staffConfirmContract).toHaveBeenCalledWith("c-1");
    expect(onChanged).toHaveBeenCalledWith(expect.objectContaining({ status: "PendingStudentConfirmation" }));
  });

  it("does not show staff confirm to a student", () => {
    render(<ContractActions contract={pendingStaff} onChanged={vi.fn()} />);
    expect(screen.queryByRole("button", { name: "Xác nhận hợp đồng" })).not.toBeInTheDocument();
  });

  it("lets the student accept a contract waiting for them", async () => {
    const user = userEvent.setup();
    vi.mocked(getMyContracts).mockResolvedValue([pendingStudent]);
    vi.mocked(studentConfirmContract).mockResolvedValue({ ...pendingStudent, status: "Active" });
    render(<MyContractsPage />);

    await user.click(await screen.findByRole("button", { name: "Đồng ý" }));

    expect(studentConfirmContract).toHaveBeenCalledWith("c-1");
    expect(await screen.findByText(/Bạn đã đồng ý/)).toBeInTheDocument();
  });

  it("sends the optional reason when the student rejects", async () => {
    const user = userEvent.setup();
    vi.mocked(getMyContracts).mockResolvedValue([pendingStudent]);
    vi.mocked(studentRejectContract).mockResolvedValue({ ...pendingStudent, status: "Rejected" });
    render(<MyContractsPage />);

    await user.click(await screen.findByRole("button", { name: "Từ chối" }));
    await user.type(screen.getByLabelText("Lý do từ chối (không bắt buộc)"), "Không phù hợp");
    await user.click(screen.getByRole("button", { name: "Xác nhận từ chối" }));

    expect(studentRejectContract).toHaveBeenCalledWith("c-1", "Không phù hợp");
  });

  it("shows no accept or reject buttons for active contracts", async () => {
    vi.mocked(getMyContracts).mockResolvedValue([contract]);
    render(<MyContractsPage />);

    await screen.findByRole("button", { name: "Xem hợp đồng HD-2026-0003" });
    expect(screen.queryByRole("button", { name: "Đồng ý" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Từ chối" })).not.toBeInTheDocument();
  });
});

describe("Renew and terminate", () => {
  const active = { ...contract, startDate: "2098-06-04", endDate: "2099-06-04" };

  beforeEach(() => {
    vi.resetAllMocks();
  });

  it("renews for two more years from the current end date", async () => {
    const renewed = { ...active, endDate: "2101-06-04" };
    vi.mocked(renewContract).mockResolvedValue(renewed);
    const onChanged = vi.fn();
    const user = userEvent.setup();
    render(<ContractActions contract={active} onChanged={onChanged} />);

    await user.click(screen.getByRole("button", { name: "Gia hạn" }));
    await user.selectOptions(screen.getByLabelText("Gia hạn thêm"), "2");
    expect(screen.getByText("Ngày kết thúc mới: 04/06/2101")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Xác nhận gia hạn" }));

    expect(renewContract).toHaveBeenCalledWith("c-1", { newEndDate: "2101-06-04" });
    expect(await screen.findByRole("status")).toHaveTextContent("Đã gia hạn hợp đồng đến 04/06/2101");
    expect(onChanged).toHaveBeenCalledWith(renewed);
  });

  it("requires a reason to terminate and shows why the API refused", async () => {
    vi.mocked(terminateContract).mockRejectedValue(
      Object.assign(new Error("409"), {
        isAxiosError: true,
        response: { data: { detail: "The student still has 1 unpaid invoice(s)" } },
      })
    );
    const onChanged = vi.fn();
    const user = userEvent.setup();
    render(<ContractActions contract={active} onChanged={onChanged} />);

    await user.click(screen.getByRole("button", { name: "Chấm dứt" }));
    const confirm = screen.getByRole("button", { name: "Xác nhận chấm dứt" });
    expect(confirm).toBeDisabled();
    await user.type(screen.getByLabelText("Lý do chấm dứt"), "Chuyển ra ngoài");
    await user.click(confirm);

    expect(terminateContract).toHaveBeenCalledWith("c-1", "Chuyển ra ngoài");
    expect(await screen.findByRole("alert")).toHaveTextContent("1 unpaid invoice");
    expect(onChanged).not.toHaveBeenCalled();
  });

  it("hides actions that the contract no longer allows", () => {
    const { rerender } = render(
      <ContractActions contract={{ ...active, endDate: "2020-01-01" }} onChanged={vi.fn()} />
    );
    expect(screen.queryByRole("button", { name: "Gia hạn" })).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Chấm dứt" })).toBeInTheDocument();

    rerender(<ContractActions contract={{ ...active, status: "Terminated" }} onChanged={vi.fn()} />);
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
  });

  it("adds years, including from 29 February", () => {
    expect(addYears("2026-12-19", 1)).toBe("2027-12-19");
    expect(addYears("2028-02-29", 1)).toBe("2029-02-28");
  });
});
