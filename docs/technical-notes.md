# Technical notes for the project report

## Architecture

The web application uses Blazor components for the interface. Components call
service interfaces in `Parking.Services`. Services use EF Core and
`ApplicationDbContext` from `Parking.Data` to access SQL Server. Tests in
`Parking.Tests` use an isolated SQLite database.

## Member 1 modules

| Module | Implementation | Requirement |
|---|---|---|
| Staff administration | Account list, staff creation, role changes, account locking and password reset (which also turns off two-factor login) | FR-02, FR-26 |
| Dashboards | Driver vehicle and notification counts; administrator account counts per role | FR-03 |
| Profile | Full name required at registration, full name and phone editable | FR-01, FR-04 |
| Vehicles | Drivers manage their own vehicles; licence plates are unique across all drivers | FR-05 |

## Member 4 modules

| Module | Implementation | Requirement |
|---|---|---|
| Shared controls | Pager, search, sorting, confirmation and alerts | FR-26 |
| Payments | CamPay collection (simulated in Development without keys), status checks, payment history and manual review | FR-15, FR-17 |
| Receipts | Receipt created after successful payment, with PDF download and browser printing | FR-16 |
| Notifications | Read and unread messages with a notification bell | FR-21 |
| Reports | Successful payment totals, date filtering and CSV download | FR-25 |
| Refunds | Cancellation policy, administrator approval and CamPay withdrawal | FR-12, BR-09 |

## Payment sequence

1. The reservation service supplies the driver, reservation reference and
   server-calculated amount to `IPaymentService.StartAsync`.
2. CamPay requests mobile money approval from the driver.
3. The application checks the transaction status. A background worker checks
   pending transactions every 30 seconds.
4. A successful payment creates a receipt and an in-app notification.
5. The revenue report, open to managers and administrators, shows successful
   payments, the paid refunds that belong to them, and the difference.
6. A payment with an unknown result waits for an administrator under
   **Payment review**. A failed payment can be tried again.

## Cancellation and refund sequence

1. The reservation service accepts the cancellation and requests a refund using
   `IRefundService.RequestAsync`.
2. The refund service calculates the amount from the original payment and the
   cancellation time.
3. An administrator reviews the request under **Refund approvals**.
4. Approval initiates a withdrawal to the original payer. Rejection sends no
   withdrawal.
5. The background worker checks the withdrawal status and notifies the driver
   after a successful payout.

The default policy is 100% at least two hours before the start, 50% between
that threshold and the start, and 0% at or after the start. The threshold and
late percentage are configurable. The 50% value is a project choice under
BR-09.

## Testing

Run `dotnet test` from the solution directory. The tests cover paging,
notifications, payment status, receipt creation, revenue reporting, refund
approval and recovery after CamPay failures. The payment tests use a fake CamPay client and do not move money.

## Integration still needed

The reservation module needs to call the payment and refund services when
booking and cancellation are implemented. Car-park revenue breakdowns and
reservation statistics need the corresponding domain models. Reservation
reminders and overstay notifications also need calls from the booking and
access-control workflows. Live CamPay
transactions have not been tested. See [CamPay notes](campay.md) for setup
and reconciliation details.
