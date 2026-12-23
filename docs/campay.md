# CamPay payments

The app defaults to the CamPay demo environment. Configure the registered app
locally with the .NET configuration system.

```bash
dotnet user-secrets set "CamPay:AppUsername" "<app username>" --project Parking.Web
dotnet user-secrets set "CamPay:AppPassword" "<app password>" --project Parking.Web
```

Keep `CamPay:Live` unset for demo. Setting it to `true` selects the live
environment and can move real money. Use a registered app for the matching
environment.

Apply the database migrations before starting the app.

```bash
dotnet ef database update -p Parking.Data -s Parking.Web
dotnet test
```

## Integration

The reservation service should call
`IPaymentService.StartAsync(userId, reservationReference, amountXaf, phone)`
using the server-calculated price and the driver's Cameroon number in
international format (2376XXXXXXXX). CamPay prompts the customer to approve
the collection. The payment history page can refresh the transaction status.
A matching successful transaction creates a printable receipt.

The reservation module is still a placeholder. Booking must be connected to
this service when that module is available, and must only confirm a reservation
after the payment succeeds. The payment service does not accept prices from a
driver-facing form.

An interrupted collection can require manual reconciliation in CamPay. Do not
start another collection for the same reservation until the first is resolved.
Automatic refunds and live payment testing are still outstanding.

Provider reference: https://github.com/CamPay/campay-python-sdk

Pending payments with a CamPay reference are now checked by a background
worker every 30 seconds while the web app is running. A successful payment
creates its receipt and in-app notification together. Payments marked
`ReviewRequired` still require manual reconciliation.

## Refund approvals

The reservation service calls `IRefundService.RequestAsync` after accepting a
cancellation, supplying the original payment ID and the reservation's UTC start.
The request uses the server clock and the original paid amount. The default
policy is a full refund at least 120 minutes before start, 50% before start
inside that window, and zero at or after start. Configure
`RefundPolicy:FullRefundMinutes` and `RefundPolicy:LateRefundPercent` to
change the first two values.

Administrators review requests under **Administration → Refund approvals**.
Approval initiates a CamPay withdrawal to the original payer number. Rejection
sends no withdrawal. The background worker checks processing withdrawals and
marks successful ones paid. The driver receives an in-app notification.

CamPay API withdrawal must be enabled for the registered app. Withdrawals may
incur fees and live mode can move real money. Requests with an unknown outcome
or missing payer number require manual review in CamPay before any further
action. Older payments created before the payer-number migration have no
stored number. The booking module still needs to call the refund service when
a cancellation is accepted.

## Reservation notifications and receipts

After booking, call `INotificationService.ScheduleReservationEndAsync` with
the driver ID, reservation reference and UTC end time. The default reminder
appears 15 minutes before the end. Update the schedule when extending a
reservation and call `CancelReservationReminderAsync` on cancellation.
Call `NotifyOverstayAsync` when an overstay is actually recorded. Repeated
calls for the same reservation reuse the existing notification.

Completed receipts can be downloaded as PDF from the driver's payment page.
