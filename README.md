# Đề tài 07 - Hệ thống hỗ trợ yêu cầu khách hàng

- **Sinh viên thực hiện:** Đặng Trần Hưng
- **Mã sinh viên:** DTC245200846
- **Lớp:** CNTT K23A

Hệ thống tiếp nhận, phân loại và xử lý yêu cầu hỗ trợ khách hàng theo kiến trúc phân tán trên nền tảng **.NET 10 (C#)**, sử dụng **ASP.NET Core Minimal API**, **RabbitMQ**, **SignalR**, **PostgreSQL** và **Docker Compose**.

## 1. Kiến trúc hệ thống

```
Client -> Support API -> RabbitMQ -> Assignment Worker -> Database
             ^                              |
             | SignalR                      | Event
             +------ Notification Service <-+
```

### Các thành phần chính

| Thành phần | Project | Cổng mặc định | Vai trò |
| :--- | :--- | :--- | :--- |
| **Web Client** | `SupportSystem.WebClient` | `8080` | Giao diện web tạo yêu cầu, lọc theo user, cập nhật trạng thái và nhận thông báo realtime qua SignalR. |
| **Support API** | `SupportSystem.SupportApi` | `5001` | ASP.NET Core Minimal API tiếp nhận/tra cứu/cập nhật ticket, lưu PostgreSQL, đẩy lệnh vào RabbitMQ và host SignalR Hub `/hubs/tickets`. |
| **Assignment Worker** | `SupportSystem.AssignmentWorker` | - | Background worker đọc hàng đợi `ticket.assignment.queue`, áp dụng quy tắc phân công nhóm/nhân viên xử lý, cập nhật DB (`New` -> `Assigned`), ghi lịch sử và phát sự kiện lên exchange `support.events`. |
| **Notification Service** | `SupportSystem.NotificationService` | `5002` | Lắng nghe sự kiện từ `ticket.notifications.queue` và kết nối SignalR Client tới `Support API` để đẩy thông báo realtime cho đúng user/ticket/dashboard liên quan. |
| **RabbitMQ** | `rabbitmq:3.13-management-alpine` | `5672` / `15672` | Message broker định tuyến command & event, có Dead-Letter Queue (DLQ) cho message lỗi. |
| **PostgreSQL** | `postgres:16-alpine` | `5432` | Lưu trữ bảng `tickets` và `ticket_histories`. |

## 2. Chức năng & API tối thiểu

### Danh sách API của Support API (`http://localhost:5001`)

- `POST /tickets` — Tạo yêu cầu hỗ trợ mới (`Status = New`), lưu lịch sử khởi tạo và đưa vào RabbitMQ (`support.commands` -> `ticket.assignment.queue`).
- `GET /tickets` — Tra cứu danh sách yêu cầu (hỗ trợ filter `?status=...&priority=...&assignedTo=...`).
- `GET /tickets/{id}` — Tra cứu chi tiết yêu cầu kèm toàn bộ lịch sử thay đổi (`histories`).
- `PATCH /tickets/{id}/status` — Cập nhật trạng thái (`New`, `Assigned`, `InProgress`, `Resolved`) hoặc người/nhóm xử lý, ghi lịch sử và phát sự kiện realtime.
- `GET /users/{userId}/tickets` — Tra cứu các yêu cầu thuộc về một `userId`.
- `GET /health` — Kiểm tra tình trạng service và kết nối PostgreSQL.
- `WS /hubs/tickets` — SignalR Hub phục vụ thông báo realtime theo nhóm `user:{userId}`, `ticket:{ticketId}` và `monitors`.

### Quy tắc phân công tự động trong Assignment Worker

1. `Priority == Critical` -> `VIP-Escalation-Team`
2. Nội dung chứa từ khóa thanh toán (`payment`, `billing`, `invoice`, `refund`, `thanh toán`, `hóa đơn`, `hoàn tiền`, `chuyển khoản`) -> `Billing-Team`
3. Nội dung chứa từ khóa kỹ thuật (`bug`, `error`, `crash`, `login`, `api`, `server`, `500`, `lỗi`, `đăng nhập`, `mật khẩu`) -> `Technical-Support-Team`
4. Nội dung chứa từ khóa tài khoản/tư vấn (`account`, `upgrade`, `tài khoản`, `tư vấn`, `hướng dẫn`) -> `Customer-Care-Team`
5. `Priority == High` -> `Senior-Support-Tier2`
6. Mặc định -> `General-Support-Tier1`

## 3. Hướng dẫn cài đặt, build và chạy hệ thống

### Cách 1: Chạy toàn bộ hệ thống bằng Docker Compose (Khuyên dùng)

Yêu cầu: đã cài **Docker Desktop** (hoặc Docker Engine + Docker Compose v2).

```bash
docker compose up --build -d
```

Kiểm tra trạng thái các container:

```bash
docker compose ps
```

Truy cập các giao diện sau khi hệ thống khởi chạy:

- **Web Client (UI)**: http://localhost:8080
- **Support API Health**: http://localhost:5001/health
- **Notification Service Health**: http://localhost:5002/health
- **RabbitMQ Management UI**: http://localhost:15672 (tài khoản mặc định: `guest` / `guest`)

Xem log theo dõi luồng xử lý qua từng service (có `CorrelationId` xuyên suốt):

```bash
docker compose logs -f support-api assignment-worker notification-service
```

Dừng hệ thống:

```bash
docker compose down
```

### Cách 2: Build và chạy local với .NET 10 SDK (khi đã bật PostgreSQL & RabbitMQ)

```bash
dotnet restore
dotnet build SupportTicketSystem.slnx
```

Chạy từng service ở các terminal riêng (cấu hình mặc định trong `appsettings.json` trỏ `localhost:5432` và `localhost:5672`):

```bash
dotnet run --project src/SupportSystem.SupportApi --urls http://localhost:5001
dotnet run --project src/SupportSystem.AssignmentWorker
dotnet run --project src/SupportSystem.NotificationService --urls http://localhost:5002
dotnet run --project src/SupportSystem.WebClient --urls http://localhost:8080
```

Chạy Console Client demo (kết nối REST + SignalR tự động gửi và theo dõi ticket):

```bash
dotnet run --project src/SupportSystem.ConsoleClient -- http://localhost:5001 user-01
```

Chạy Unit Tests (xUnit):

```bash
dotnet test SupportTicketSystem.slnx
```

## 4. Kiểm thử API nhanh (PowerShell / curl)

Tạo ticket mới:

```bash
curl -X POST http://localhost:5001/tickets \
  -H "Content-Type: application/json" \
  -d '{
    "userId": "user-01",
    "senderName": "Nguyễn Văn An",
    "title": "Lỗi thanh toán hóa đơn",
    "description": "Tôi bị trừ tiền 2 lần khi thanh toán hóa đơn tháng 12",
    "priority": "High"
  }'
```

Tra cứu danh sách và chi tiết:

```bash
curl http://localhost:5001/tickets
curl http://localhost:5001/users/user-01/tickets
curl http://localhost:5001/tickets/<TICKET_ID>
```

Cập nhật trạng thái:

```bash
curl -X PATCH http://localhost:5001/tickets/<TICKET_ID>/status \
  -H "Content-Type: application/json" \
  -d '{
    "status": "InProgress",
    "changedBy": "minh.tran",
    "note": "Đang đối soát giao dịch với cổng thanh toán"
  }'
```

## 5. Kịch bản kiểm thử khả năng phục hồi (Resilience)

1. **Tạm dừng `assignment-worker` khi gửi ticket mới:**
   - Chạy `docker compose stop assignment-worker`.
   - Gửi `POST /tickets` trên Web Client -> `Support API` vẫn tiếp nhận bình thường (`Status = New`), message được lưu bền vững trong RabbitMQ `ticket.assignment.queue`.
   - Chạy `docker compose start assignment-worker` -> Worker tự động kết nối lại, xử lý hết message tồn đọng, cập nhật `Assigned` vào PostgreSQL và phát sự kiện realtime.
2. **Tạm dừng `notification-service` hoặc `support-api`:**
   - Các sự kiện trong `ticket.notifications.queue` được giữ lại an toàn cho tới khi `Notification Service` ACK sau khi gửi SignalR thành công.
   - `Support API` có bộ đệm retry nền nếu RabbitMQ tạm thời gián đoạn lúc gửi message.
   - `Notification Service` sử dụng `WithAutomaticReconnect` để tự động kết nối lại SignalR Hub khi `Support API` khởi động lại.
