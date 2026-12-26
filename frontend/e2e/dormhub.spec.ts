import { expect, test } from "@playwright/test";
import { createDormFixture, loginViaUi, STUDENT_PASSWORD } from "./helpers.ts";

test("đăng nhập: sai mật khẩu bị từ chối, đúng mật khẩu vào trang tổng quan", async ({ page }) => {
  await loginViaUi(page, "manager", "sai-mat-khau");
  await expect(page.getByText("Đăng nhập thất bại")).toBeVisible();

  await page.getByLabel("Mật khẩu").fill("Manager@123");
  await page.getByRole("button", { name: "Đăng nhập" }).click();

  await expect(page.getByRole("heading", { name: "Tổng quan", level: 1 })).toBeVisible();
  await expect(page.getByRole("button", { name: "Đăng xuất" })).toBeVisible();
});

test("xếp phòng: hợp đồng vừa tạo hiện trong danh sách và mở được chi tiết", async ({ page, request }) => {
  // Giao diện hiện chỉ xem hợp đồng, nên việc xếp phòng được thực hiện qua API.
  const dorm = await createDormFixture(request);

  await loginViaUi(page, "manager", "Manager@123");
  await page.getByRole("button", { name: "Hợp đồng" }).click();

  const row = page.getByRole("row").filter({ hasText: dorm.studentCode });
  await expect(row).toBeVisible();
  await row.getByRole("button", { name: "Xem chi tiết" }).click();

  const detail = page.locator(".contract-modal");
  await expect(detail.getByText("Chi tiết hợp đồng")).toBeVisible();
  await expect(detail.getByText(dorm.studentCode, { exact: true })).toBeVisible();
  await expect(detail.getByText(dorm.roomNumber, { exact: true })).toBeVisible();
});

test("hóa đơn: nhân viên thu tiền, sinh viên thấy hóa đơn của mình đã thanh toán", async ({ page, request }) => {
  const dorm = await createDormFixture(request, { withInvoice: true });

  // Nhân viên mở hóa đơn và thu tiền
  await loginViaUi(page, "manager", "Manager@123");
  await page.getByRole("button", { name: "Hóa đơn", exact: true }).click();

  const row = page.getByRole("row").filter({ hasText: dorm.studentCode });
  await expect(row.getByText("Chưa thanh toán")).toBeVisible();
  await row.getByRole("button", { name: /Chi tiết hóa đơn/ }).click();

  const dialog = page.getByRole("dialog");
  await expect(dialog.getByText(/625\.000/)).toBeVisible();
  await dialog.getByRole("button", { name: "Thu tiền" }).click();
  await dialog.getByRole("button", { name: "Xác nhận thanh toán" }).click();
  await expect(dialog.getByText("Đã thanh toán")).toBeVisible();

  // Sinh viên đăng nhập, thấy "Hóa đơn của tôi" và không thấy trang quản lý
  await page.getByRole("button", { name: "Đóng", exact: true }).click();
  await page.getByRole("button", { name: "Đăng xuất" }).click();
  await loginViaUi(page, dorm.studentCode, STUDENT_PASSWORD);

  await expect(page.getByRole("heading", { name: "Hóa đơn của tôi", level: 1 })).toBeVisible();
  await expect(page.getByRole("button", { name: "Hợp đồng", exact: true })).toHaveCount(0);
  const myRow = page.getByRole("row").filter({ hasText: "Đã thanh toán" });
  await expect(myRow).toHaveCount(1);
  await expect(myRow.getByText(/625\.000/)).toBeVisible();
});

test("đơn đăng ký: sinh viên nộp, quản lý duyệt, sinh viên thấy hợp đồng", async ({ page, request }) => {
  const dorm = await createDormFixture(request, { withContract: false });

  await loginViaUi(page, dorm.studentCode, STUDENT_PASSWORD);
  await page.getByRole("button", { name: "Đơn đăng ký của tôi" }).click();
  await page.getByLabel("Thời hạn").selectOption("TwoYears");
  await page.getByRole("button", { name: "Nộp đơn", exact: true }).click();
  await expect(page.getByText("Đã nộp đơn.")).toBeVisible();
  await expect(page.getByText("Chờ duyệt", { exact: true })).toBeVisible();
  await page.getByRole("button", { name: "Đăng xuất" }).click();

  await loginViaUi(page, "manager", "Manager@123");
  await page.getByRole("button", { name: "Đơn đăng ký", exact: true }).click();
  await page.getByRole("button", { name: `Xét duyệt đơn của ${dorm.studentName}` }).click();
  const dialog = page.getByRole("dialog");
  const room = dialog.getByRole("option", { name: new RegExp(dorm.roomNumber) });
  await dialog.getByLabel("Xếp vào phòng").selectOption(await room.getAttribute("value"));
  await dialog.getByRole("button", { name: "Duyệt và tạo hợp đồng" }).click();
  await expect(page.getByText(`Đã duyệt đơn của ${dorm.studentName}`)).toBeVisible();
  await page.getByRole("button", { name: "Đăng xuất" }).click();

  await loginViaUi(page, dorm.studentCode, STUDENT_PASSWORD);
  await page.getByRole("button", { name: "Hợp đồng của tôi" }).click();
  await expect(page.getByText(/HD-\d{4}-\d{4}/).first()).toBeVisible();
  await expect(page.getByText(new RegExp(dorm.roomNumber)).first()).toBeVisible();
});

test("hợp đồng: quản lý gia hạn 1 năm rồi chấm dứt có lý do", async ({ page, request }) => {
  const dorm = await createDormFixture(request);

  await loginViaUi(page, "manager", "Manager@123");
  await page.getByRole("button", { name: "Hợp đồng", exact: true }).click();
  const row = page.getByRole("row").filter({ hasText: dorm.studentCode });
  await row.getByRole("button", { name: "Xem chi tiết" }).click();

  const detail = page.locator(".contract-modal");
  await detail.getByRole("button", { name: "Gia hạn" }).click();
  await detail.getByRole("button", { name: "Xác nhận gia hạn" }).click();
  await expect(detail.getByText(/Đã gia hạn hợp đồng đến/)).toBeVisible();

  await detail.getByRole("button", { name: "Chấm dứt", exact: true }).click();
  await detail.getByLabel("Lý do chấm dứt").fill("Sinh viên chuyển ra ngoài");
  await detail.getByRole("button", { name: "Xác nhận chấm dứt" }).click();
  await expect(detail.getByText("Đã chấm dứt hợp đồng.")).toBeVisible();
  await expect(detail.getByText("Sinh viên chuyển ra ngoài", { exact: true })).toBeVisible();

  const history = detail.locator(".ct-history li");
  await expect(history).toHaveCount(5);
  await expect(history.first()).toContainText("Chấm dứt. Lý do: Sinh viên chuyển ra ngoài");
  await expect(history.nth(1)).toContainText("manager");
  await expect(history.last()).toContainText("Tạo hợp đồng");
  await expect(detail.getByRole("button", { name: "Gia hạn" })).toHaveCount(0);
});
