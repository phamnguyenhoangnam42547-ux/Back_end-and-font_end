import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import {
  createContract,
  createRoom,
  getBuildings,
  getContractHistory,
  getContracts,
  getRoomResidents,
  getRooms,
  getStudents,
  transferRoom,
  type Building,
  type Contract,
  type Room,
  type Student,
} from "../../services/api";
import ContractHistory from "../contracts/ContractHistory";
import RoomsPage from "./RoomsPage";

vi.mock("../../services/api", async (importOriginal) => {
  const actual = await importOriginal<typeof import("../../services/api")>();
  return {
    ...actual,
    getBuildings: vi.fn(),
    getRooms: vi.fn(),
    getStudents: vi.fn(),
    getContracts: vi.fn(),
    getContractHistory: vi.fn(),
    getRoomResidents: vi.fn(),
    createRoom: vi.fn(),
    updateRoom: vi.fn(),
    createContract: vi.fn(),
    transferRoom: vi.fn(),
  };
});

const buildings: Building[] = [
  { id: "b-1", name: "Block A", address: "Khu Tay" },
  { id: "b-2", name: "Block B", address: "Khu Dong" },
];

const openRoom: Room = {
  id: "r-1",
  building: "Block A",
  number: "A101",
  capacity: 4,
  occupied: 1,
  monthlyPrice: 300_000,
  status: "Available",
};

const fullRoom: Room = {
  id: "r-2",
  building: "Block A",
  number: "A102",
  capacity: 2,
  occupied: 2,
  monthlyPrice: 350_000,
  status: "Available",
};

const maintenanceRoom: Room = {
  id: "r-3",
  building: "Block B",
  number: "B201",
  capacity: 4,
  occupied: 0,
  monthlyPrice: 300_000,
  status: "Maintenance",
};

const students: Student[] = [
  { id: "s-1", studentCode: "SV001", fullName: "Nguyen Van An", email: "an@dthu.edu.vn", phone: "0901" },
  { id: "s-2", studentCode: "SV002", fullName: "Tran Thi Binh", email: "binh@dthu.edu.vn", phone: "0902" },
];

const activeContract: Contract = {
  id: "c-1",
  studentId: "s-1",
  studentCode: "SV001",
  studentName: "Nguyen Van An",
  roomId: "r-1",
  building: "Block A",
  roomNumber: "A101",
  startDate: "2026-11-01",
  endDate: "2027-05-01",
  status: "Active",
  terminatedOn: null,
};

describe("Rooms, capacity, assignment and transfer UI", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.mocked(getBuildings).mockResolvedValue(buildings);
    vi.mocked(getRooms).mockResolvedValue([openRoom, fullRoom, maintenanceRoom]);
    vi.mocked(getStudents).mockResolvedValue(students);
    vi.mocked(getContracts).mockResolvedValue([activeContract]);
    vi.mocked(getRoomResidents).mockResolvedValue([
      {
        contractId: "c-1",
        studentId: "s-1",
        studentCode: "SV001",
        fullName: "Nguyen Van An",
        startDate: "2026-11-01",
        endDate: "2027-05-01",
      },
    ]);
  });

  it("displays rooms with live occupancy, free beds, and disables assignment for full/maintenance rooms", async () => {
    render(<RoomsPage isAdmin={true} />);

    const openRow = (await screen.findByText("A101")).closest("tr")!;
    expect(within(openRow).getByText("1/4")).toBeInTheDocument();
    expect(within(openRow).getByText("Còn 3 chỗ")).toBeInTheDocument();
    expect(within(openRow).getByRole("button", { name: "Xếp phòng A101" })).toBeEnabled();

    const fullRow = screen.getByText("A102").closest("tr")!;
    expect(within(fullRow).getByText("2/2")).toBeInTheDocument();
    expect(within(fullRow).getByText("Đã đầy")).toBeInTheDocument();
    expect(within(fullRow).getByRole("button", { name: "Xếp phòng A102" })).toBeDisabled();

    const maintRow = screen.getByText("B201").closest("tr")!;
    expect(within(maintRow).getByText("Đang bảo trì")).toBeInTheDocument();
    expect(within(maintRow).getByRole("button", { name: "Xếp phòng B201" })).toBeDisabled();
  });

  it("filters rooms by building and vacancy through the API", async () => {
    vi.mocked(getRooms).mockImplementation(async (params) => {
      if (params?.onlyWithVacancy) return [openRoom];
      if (params?.buildingId === "b-2") return [maintenanceRoom];
      return [openRoom, fullRoom, maintenanceRoom];
    });

    const user = userEvent.setup();
    render(<RoomsPage isAdmin={false} />);
    await screen.findByText("A102");

    await user.click(screen.getByLabelText("Chỉ hiện phòng còn chỗ trống"));

    await waitFor(() =>
      expect(getRooms).toHaveBeenCalledWith({ onlyWithVacancy: true, buildingId: undefined })
    );
    await waitFor(() => expect(screen.queryByText("A102")).not.toBeInTheDocument());
    expect(screen.getByText("A101")).toBeInTheDocument();
  });

  it("assigns a student to a room via the assignment modal", async () => {
    vi.mocked(createContract).mockResolvedValue({
      ...activeContract,
      id: "c-2",
      studentId: "s-2",
      studentCode: "SV002",
      studentName: "Tran Thi Binh",
    });

    const user = userEvent.setup();
    render(<RoomsPage isAdmin={true} />);

    await user.click(await screen.findByRole("button", { name: "Xếp phòng A101" }));
    const dialog = await screen.findByRole("dialog");

    await user.selectOptions(within(dialog).getByLabelText("Sinh viên"), "s-2");
    await user.click(within(dialog).getByRole("button", { name: "Xác nhận xếp phòng" }));

    await waitFor(() =>
      expect(createContract).toHaveBeenCalledWith(
        expect.objectContaining({ studentId: "s-2", roomId: "r-1" })
      )
    );
    expect(await screen.findByText(/Đã xếp sinh viên SV002/)).toBeInTheDocument();
  });

  it("shows the API 409 conflict message when assigning into a full room fails", async () => {
    vi.mocked(createContract).mockRejectedValue(
      Object.assign(new Error("Conflict"), {
        isAxiosError: true,
        response: { status: 409, data: { detail: "Room A102 is full (2/2)." } },
      })
    );

    const user = userEvent.setup();
    render(<RoomsPage isAdmin={false} />);
    await screen.findByText("A101");

    // Open top-level assign button and pick full room A102
    await user.click(screen.getByRole("button", { name: "Xếp phòng" }));
    const dialog = await screen.findByRole("dialog");
    await user.selectOptions(within(dialog).getByLabelText("Sinh viên"), "s-2");
    await user.selectOptions(within(dialog).getByLabelText("Phòng"), "r-2");
    await user.click(within(dialog).getByRole("button", { name: "Xác nhận xếp phòng" }));

    expect(await within(dialog).findByRole("alert")).toHaveTextContent("Room A102 is full (2/2).");
  });

  it("transfers an active resident to another room", async () => {
    const spareRoom: Room = {
      id: "r-4",
      building: "Block B",
      number: "B105",
      capacity: 4,
      occupied: 0,
      monthlyPrice: 320_000,
      status: "Available",
    };
    vi.mocked(getRooms).mockResolvedValue([openRoom, spareRoom]);
    vi.mocked(transferRoom).mockResolvedValue({
      ...activeContract,
      roomId: "r-4",
      building: "Block B",
      roomNumber: "B105",
    });

    const user = userEvent.setup();
    render(<RoomsPage isAdmin={true} />);
    await screen.findByText("A101");

    await user.click(screen.getByRole("button", { name: "Chuyển phòng" }));
    const dialog = await screen.findByRole("dialog");

    await user.selectOptions(within(dialog).getByLabelText("Sinh viên đang lưu trú"), "c-1");
    await user.selectOptions(within(dialog).getByLabelText("Phòng đích"), "r-4");
    await user.click(within(dialog).getByRole("button", { name: "Xác nhận chuyển phòng" }));

    await waitFor(() =>
      expect(transferRoom).toHaveBeenCalledWith({ contractId: "c-1", targetRoomId: "r-4" })
    );
    expect(await screen.findByText(/Đã chuyển sinh viên SV001 sang phòng Block B - B105/)).toBeInTheDocument();
  });

  it("allows admin to create a new room and hides admin-only actions for manager", async () => {
    vi.mocked(createRoom).mockResolvedValue({
      id: "r-new",
      building: "Block A",
      number: "A301",
      capacity: 6,
      occupied: 0,
      monthlyPrice: 280_000,
      status: "Available",
    });

    const user = userEvent.setup();
    const { unmount } = render(<RoomsPage isAdmin={true} />);
    await screen.findByText("A101");

    await user.click(screen.getByRole("button", { name: "Thêm phòng" }));
    const dialog = await screen.findByRole("dialog");
    await user.selectOptions(within(dialog).getByLabelText("Tòa nhà"), "b-1");
    await user.type(within(dialog).getByLabelText("Số phòng"), "A301");
    await user.clear(within(dialog).getByLabelText("Sức chứa (giường)"));
    await user.type(within(dialog).getByLabelText("Sức chứa (giường)"), "6");
    await user.clear(within(dialog).getByLabelText("Giá mỗi tháng (VND)"));
    await user.type(within(dialog).getByLabelText("Giá mỗi tháng (VND)"), "280000");
    await user.click(within(dialog).getByRole("button", { name: "Tạo phòng" }));

    await waitFor(() =>
      expect(createRoom).toHaveBeenCalledWith({
        buildingId: "b-1",
        number: "A301",
        capacity: 6,
        monthlyPrice: 280_000,
      })
    );

    unmount();
    render(<RoomsPage isAdmin={false} />);
    await screen.findByText("A101");
    expect(screen.queryByRole("button", { name: "Thêm phòng" })).not.toBeInTheDocument();
  });

  it("renders Transferred room events inside ContractHistory", async () => {
    vi.mocked(getContractHistory).mockResolvedValue([
      {
        action: "Transferred",
        oldEndDate: null,
        endDate: "2027-05-01",
        note: "Từ Block A - A101 sang Block B - B105 (giá 300,000 → 350,000 đ/tháng)",
        performedBy: "manager",
        occurredAtUtc: "2026-12-20T09:00:00Z",
      },
    ]);

    render(<ContractHistory contract={activeContract} />);

    expect(
      await screen.findByText(/Chuyển phòng: Từ Block A - A101 sang Block B - B105/)
    ).toBeInTheDocument();
    expect(screen.getByText(/manager/)).toBeInTheDocument();
  });
});
