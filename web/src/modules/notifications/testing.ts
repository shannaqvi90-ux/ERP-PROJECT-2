/** Records the notifications screens' tests serve (API shapes as the server answers them). */
export const notificationRow = () => ({
  id: "n1", titleEn: "Approval needed", titleAr: "مطلوب موافقة", bodyEn: "\"Office chairs\" waits for your approval (step: Administrator approval).", bodyAr: "«كراسي مكتب» بانتظار موافقتك (الخطوة: اعتماد المدير).",
  notificationKind: "approvals.requested", link: "/approvals/inbox/r1", recordType: "approvals.requests", recordId: "r1", isRead: false, createdAt: "2026-11-20T08:00:00Z", readAt: null, version: 1,
});

export const preferences = () => [
  { kind: "approvals.requested", nameEn: "Approval needed", nameAr: "مطلوب موافقة", descriptionEn: "A request waits for you to approve it.", descriptionAr: "طلب بانتظار موافقتك.", required: false, hasInApp: true, inApp: true, email: true },
  { kind: "identity.invitation", nameEn: "Invitation to the workspace", nameAr: "دعوة إلى مساحة العمل", descriptionEn: null, descriptionAr: null, required: true, hasInApp: false, inApp: false, email: true },
];

export const mailRow = () => ({ id: "e1", mailSubject: "Approval needed", mailTo: "admin@alnoor.example", deliveryState: "caught", mailKind: "approvals.requested", language: "en", transport: "catcher", sentAt: "2026-11-20T08:00:00Z", version: 1 });
export const mail = () => ({ id: "e1", subject: "Approval needed", body: "\"Office chairs\" waits for your approval.", toAddress: "admin@alnoor.example", language: "en", kind: "approvals.requested", status: "caught", transport: "catcher", errorText: null, sentAt: "2026-11-20T08:00:00Z", caught: true });
