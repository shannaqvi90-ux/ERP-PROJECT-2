import { act } from "react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { mockFetch, render, settle, setInput, submit, type Rendered } from "../../test/render";
import { localeOf } from "../../kernel/i18n";
import { App } from "./App";

let view: Rendered | undefined;

beforeEach(() => {
  localStorage.clear();
  window.history.replaceState(null, "", "/");
});

afterEach(() => view?.unmount());

const session = {
  authenticated: true,
  user: { id: "u1", email: "admin@alnoor.example", displayName: "Mariam Al Mansoori", language: "en" },
  tenant: { id: "t1", code: "alnoor", nameEn: "Al Noor Trading LLC", nameAr: "شركة النور للتجارة ذ.م.م" },
  permissions: ["identity.users.read"],
  menu: [{ key: "identity.users", labelKey: "identity.menu.users", path: "/identity/users", group: "settings" }],
  expiresAt: "2026-10-03T09:00:00Z",
};

describe("sign-in screen", () => {
  it("starts in Arabic, right to left, when the device prefers Arabic", async () => {
    localStorage.setItem("erp.language", "ar");
    mockFetch(() => ({ status: 200, body: { authenticated: false } }));
    view = await render(<App />);
    await settle();
    expect(document.documentElement.dir).toBe("rtl");
    expect(document.documentElement.lang).toBe("ar");
    expect(view.container.textContent).toContain("تسجيل الدخول");
  });

  it("validates in the screen language without calling the server", async () => {
    const calls = mockFetch(() => ({ status: 200, body: { authenticated: false } }));
    view = await render(<App language="ar" />);
    await settle();
    await submit(view.container);
    expect(view.container.textContent).toContain("أدخل بريدك الإلكتروني.");
    expect(calls.filter((c) => c.url.includes("sign-in"))).toHaveLength(0);
  });

  it("focuses the password when this device remembers the e-mail, then signs in to the shell", async () => {
    localStorage.setItem("erp.lastEmail", "admin@alnoor.example");
    const calls = mockFetch((method, url) => {
      if (url === "/api/auth/session") return { status: 200, body: { authenticated: false } };
      if (method === "POST" && url === "/api/auth/sign-in") return { status: 200, body: session };
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    const password = view.container.querySelector<HTMLInputElement>('input[name="password"]')!;
    expect(document.activeElement).toBe(password);
    setInput(password, "Demo-Pass-2026");
    await submit(view.container);
    await settle();
    const signIn = calls.find((c) => c.url === "/api/auth/sign-in")!;
    expect(signIn.body).toEqual({ email: "admin@alnoor.example", password: "Demo-Pass-2026" });
    expect(signIn.headers["X-Erp-Request"]).toBe("1");
    expect(view.container.textContent).toContain("Welcome, Mariam Al Mansoori");
    expect(view.container.querySelector("nav")!.textContent).toBe("Users");
  });

  it("re-renders a failed sign-in in the new language after switching, with nothing left in the old one", async () => {
    mockFetch((method, url) => {
      if (url === "/api/auth/session") return { status: 200, body: { authenticated: false } };
      if (method === "POST" && url === "/api/auth/sign-in")
        return { status: 401, body: { title: "Sign-in failed. Check your e-mail and password and try again.", code: "auth.signInFailed" } };
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    setInput(view.container.querySelector<HTMLInputElement>('input[name="email"]')!, "admin@alnoor.example");
    setInput(view.container.querySelector<HTMLInputElement>('input[name="password"]')!, "wrong-password");
    await submit(view.container);
    await settle();
    const alert = () => view!.container.querySelector('[role="alert"]')!;
    expect(alert().textContent).toBe("Sign-in failed. Check your e-mail and password and try again.");
    await act(async () => view!.container.querySelector<HTMLButtonElement>("button.lang-toggle")!.click());
    await settle();
    expect(document.documentElement.dir).toBe("rtl");
    expect(alert().textContent).toBe("تعذّر تسجيل الدخول. تحقّق من البريد الإلكتروني وكلمة المرور ثم حاول مرة أخرى.");
    expect(alert().getAttribute("lang")).toBeNull();
  });

  it("says a paused sign-in is paused, until when and for how long, in English and after switching to Arabic", async () => {
    mockFetch((method, url) => {
      if (url === "/api/auth/session") return { status: 200, body: { authenticated: false } };
      if (method === "POST" && url === "/api/auth/sign-in")
        return {
          status: 429,
          body: { title: "Too many failed sign-ins (server words).", code: "auth.signInPaused", pausedUntil: "2026-10-17T10:15:00Z", retryAfterSeconds: 14 * 60 + 30 },
        };
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    setInput(view.container.querySelector<HTMLInputElement>('input[name="email"]')!, "admin@alnoor.example");
    const password = view.container.querySelector<HTMLInputElement>('input[name="password"]')!;
    setInput(password, "Demo-Pass-2026");
    const sent = Date.now();
    await submit(view.container);
    await settle();
    const alert = () => view!.container.querySelector('[role="alert"]')!;
    // The time on this device's clock: when the answer came plus the seconds left.
    const timeAt = (at: number) => new Intl.DateTimeFormat(localeOf("en"), { timeStyle: "short" }).format(new Date(at + (14 * 60 + 30) * 1000));
    const expected = (at: number) =>
      `Too many failed sign-ins with this e-mail address from this device. Sign-in with it from here is paused until ${timeAt(at)} (about 15 minutes). Wait until then, or ask your administrator to allow sign-in again.`;
    expect([expected(sent), expected(Date.now())]).toContain(alert().textContent);
    // The password is cleared and the keyboard stays on it; no extra "may pause" hint beside the pause itself.
    expect(password.value).toBe("");
    expect(document.activeElement).toBe(password);
    expect(view.container.querySelector(".signin-pause-hint")).toBeNull();
    await act(async () => view!.container.querySelector<HTMLButtonElement>("button.lang-toggle")!.click());
    await settle();
    expect(alert().textContent).toContain("توقف تسجيل الدخول به من هنا حتى");
    expect(alert().textContent).toContain("15 دقيقة تقريبًا");
    expect(alert().textContent).not.toMatch(/[A-Za-z]/);
    expect(alert().getAttribute("lang")).toBeNull();
  });

  it("on a shared address says the failures may not be this person's and shows the device code to be let in with, in English and Arabic", async () => {
    mockFetch((method, url) => {
      if (url === "/api/auth/session") return { status: 200, body: { authenticated: false } };
      if (method === "POST" && url === "/api/auth/sign-in")
        return {
          status: 429,
          body: {
            title: "Paused (server words).",
            code: "auth.signInPaused",
            pausedUntil: "2026-10-19T10:15:00Z",
            retryAfterSeconds: 14 * 60 + 30,
            sharedAddress: true,
            deviceCode: "K7QM-3XRA",
          },
        };
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    setInput(view.container.querySelector<HTMLInputElement>('input[name="email"]')!, "admin@alnoor.example");
    setInput(view.container.querySelector<HTMLInputElement>('input[name="password"]')!, "Demo-Pass-2026");
    await submit(view.container);
    await settle();
    const alert = () => view!.container.querySelector('[role="alert"]')!;
    expect(alert().textContent).toContain("from this network address, which many people share (a gateway or proxy), so they may not have been yours.");
    expect(alert().textContent).toContain("Sign-in with it from here is paused until");
    expect(alert().textContent).toContain("give the device code below to your administrator, or enter it under My account");
    expect(alert().textContent).not.toContain("from this device.");
    const code = view.container.querySelector("[data-device-code]")!;
    expect(code.textContent).toBe("K7QM-3XRA");
    expect(code.getAttribute("dir")).toBe("ltr");
    expect(view.container.querySelector(".signin-device-code")!.textContent).toBe("Device code: K7QM-3XRA");
    await act(async () => view!.container.querySelector<HTMLButtonElement>("button.lang-toggle")!.click());
    await settle();
    expect(alert().textContent).toContain("ويشترك فيه أشخاص كثيرون");
    expect(alert().textContent).toContain("توقف تسجيل الدخول به من هنا حتى");
    expect(alert().textContent).toContain("15 دقيقة تقريبًا");
    expect(view.container.querySelector(".signin-device-code")!.textContent).toBe("رمز الجهاز: K7QM-3XRA");
    // Apart from the code itself, every word is Arabic.
    expect(alert().textContent!.replace("K7QM-3XRA", "")).not.toMatch(/[A-Za-z]/);
  });

  it("keeps an unrecognised server message in its own language and direction after switching", async () => {
    mockFetch((method, url) => {
      if (url === "/api/auth/session") return { status: 200, body: { authenticated: false } };
      if (method === "POST" && url === "/api/auth/sign-in") return { status: 503, body: { title: "Service unavailable. Try again shortly.", code: "http.503" } };
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    setInput(view.container.querySelector<HTMLInputElement>('input[name="email"]')!, "admin@alnoor.example");
    setInput(view.container.querySelector<HTMLInputElement>('input[name="password"]')!, "x");
    await submit(view.container);
    await settle();
    await act(async () => view!.container.querySelector<HTMLButtonElement>("button.lang-toggle")!.click());
    await settle();
    const alert = view.container.querySelector('[role="alert"]')!;
    expect(alert.textContent).toBe("Service unavailable. Try again shortly.");
    expect(alert.getAttribute("lang")).toBe("en");
    expect(alert.getAttribute("dir")).toBe("auto");
  });

  it("keeps the keyboard in the form after switching language", async () => {
    mockFetch(() => ({ status: 200, body: { authenticated: false } }));
    view = await render(<App language="en" />);
    await settle();
    const email = view.container.querySelector<HTMLInputElement>('input[name="email"]')!;
    expect(document.activeElement).toBe(email);
    const toggle = view.container.querySelector<HTMLButtonElement>("button.lang-toggle")!;
    toggle.focus();
    await act(async () => toggle.click());
    await settle();
    expect(document.documentElement.dir).toBe("rtl");
    expect(document.activeElement).toBe(email);
    setInput(email, "admin@alnoor.example");
    await act(async () => view!.container.querySelector<HTMLButtonElement>("button.lang-toggle")!.click());
    await settle();
    expect(document.documentElement.dir).toBe("ltr");
    expect(document.activeElement).toBe(view.container.querySelector('input[name="password"]'));
  });

  it("shows the step that finishes a first sign-in in the person's own language, right to left for Arabic, with the keyboard in the new password", async () => {
    // An Arabic-speaking owner on an English browser (critic p00 r25, r26): the server tells the
    // account's language only with this answer, after the e-mail and set-up code were verified.
    mockFetch((_method, url) => {
      if (url === "/api/auth/session") return { status: 200, body: { authenticated: false } };
      return { status: 409, body: { title: "اختر كلمة مرور جديدة لإكمال تسجيل الدخول.", code: "auth.passwordChangeRequired", language: "ar" } };
    });
    view = await render(<App language="en" />);
    await settle();
    expect(document.documentElement.dir).toBe("ltr");
    setInput(view.container.querySelector<HTMLInputElement>('input[name="email"]')!, "owner@emptyco.example");
    setInput(view.container.querySelector<HTMLInputElement>('input[name="password"]')!, "ABCD-EFGH-JKLM");
    await submit(view.container);
    await settle();
    expect(document.documentElement.lang).toBe("ar");
    expect(document.documentElement.dir).toBe("rtl");
    const newPassword = view.container.querySelector<HTMLInputElement>('input[name="newPassword"]')!;
    expect(newPassword).not.toBeNull();
    expect(document.activeElement).toBe(newPassword);
    const labels = Array.from(view.container.querySelectorAll("label")).map((label) => label.textContent ?? "").join(" ");
    expect(labels).not.toMatch(/New password|Repeat the new password/);
    expect(labels).toMatch(/[؀-ۿ]/);
    expect(view.container.querySelector("#signin-error")!.textContent).toMatch(/[؀-ۿ]/);
    expect(view.container.textContent).not.toContain("Choose a new password to finish signing in.");
  });

  it("keeps the step in English for an English account, and ignores a language it does not know", async () => {
    let answer: string | undefined = "en";
    mockFetch((_method, url) => {
      if (url === "/api/auth/session") return { status: 200, body: { authenticated: false } };
      return { status: 409, body: { title: "Choose a new password to finish signing in.", code: "auth.passwordChangeRequired", language: answer } };
    });
    view = await render(<App language="en" />);
    await settle();
    setInput(view.container.querySelector<HTMLInputElement>('input[name="email"]')!, "owner@emptyco.example");
    setInput(view.container.querySelector<HTMLInputElement>('input[name="password"]')!, "ABCD-EFGH-JKLM");
    await submit(view.container);
    await settle();
    expect(document.documentElement.dir).toBe("ltr");
    expect(view.container.querySelector('#signin-error')!.textContent).toContain("Choose a new password");
    view.unmount();
    answer = "fr";
    view = await render(<App language="en" />);
    await settle();
    setInput(view.container.querySelector<HTMLInputElement>('input[name="email"]')!, "owner@emptyco.example");
    setInput(view.container.querySelector<HTMLInputElement>('input[name="password"]')!, "ABCD-EFGH-JKLM");
    await submit(view.container);
    await settle();
    expect(document.documentElement.lang).toBe("en");
    expect(view.container.querySelector<HTMLInputElement>('input[name="newPassword"]')).not.toBeNull();
  });

  it("shows the server's message after a failed sign-in and clears the password", async () => {
    mockFetch((_method, url) => {
      if (url === "/api/auth/session") return { status: 200, body: { authenticated: false } };
      return { status: 401, body: { title: "Sign-in failed. Check your e-mail and password.", code: "auth.signInFailed" } };
    });
    view = await render(<App language="en" />);
    await settle();
    setInput(view.container.querySelector<HTMLInputElement>('input[name="email"]')!, "x@y.example");
    setInput(view.container.querySelector<HTMLInputElement>('input[name="password"]')!, "wrong-password");
    await submit(view.container);
    await settle();
    expect(view.container.querySelector('[role="alert"]')!.textContent).toContain("Sign-in failed");
    expect(view.container.querySelector<HTMLInputElement>('input[name="password"]')!.value).toBe("");
  });

  function pressEnter(target: HTMLElement): boolean {
    const event = new KeyboardEvent("keydown", { key: "Enter", bubbles: true, cancelable: true });
    act(() => {
      target.dispatchEvent(event);
    });
    return event.defaultPrevented;
  }

  const signedOut = () => (method: string, url: string) => {
    if (url === "/api/auth/session") return { status: 200, body: { authenticated: false } };
    if (method === "POST" && url === "/api/auth/sign-in") return { status: 200, body: session };
    return { status: 404, body: {} };
  };

  it("goes on to the password with Enter in the e-mail field, without an error or a call", async () => {
    const calls = mockFetch(signedOut());
    view = await render(<App language="en" />);
    await settle();
    const email = view.container.querySelector<HTMLInputElement>('input[name="email"]')!;
    setInput(email, "admin@alnoor.example");
    expect(pressEnter(email)).toBe(true);
    expect(document.activeElement).toBe(view.container.querySelector('input[name="password"]'));
    expect(view.container.querySelector(".field-error")).toBeNull();
    expect(calls.filter((c) => c.url.includes("sign-in"))).toHaveLength(0);
  });

  it("stays in the e-mail field on Enter when the e-mail is not valid, and says why", async () => {
    mockFetch(signedOut());
    view = await render(<App language="ar" />);
    await settle();
    const email = view.container.querySelector<HTMLInputElement>('input[name="email"]')!;
    setInput(email, "admin");
    expect(pressEnter(email)).toBe(true);
    expect(document.activeElement).toBe(email);
    expect(view.container.querySelector(".field-error")!.textContent).toBe("أدخل عنوان بريد إلكتروني صحيحًا.");
  });

  it("on the team's sign-in address fills in the domain: the local part signs in", async () => {
    window.history.replaceState(null, "", "/?domain=Alnoor.Example");
    const calls = mockFetch(signedOut());
    view = await render(<App language="en" />);
    await settle();
    const email = view.container.querySelector<HTMLInputElement>('input[name="email"]')!;
    expect(document.activeElement).toBe(email);
    expect(view.container.querySelector("#email-domain")!.textContent).toContain("@alnoor.example");
    expect(email.getAttribute("aria-describedby")).toBe("email-domain email-moves-on");
    setInput(email, "admin");
    pressEnter(email);
    const password = view.container.querySelector<HTMLInputElement>('input[name="password"]')!;
    expect(document.activeElement).toBe(password);
    setInput(password, "Demo-Pass-2026");
    await submit(view.container);
    await settle();
    expect(calls.find((c) => c.url === "/api/auth/sign-in")!.body).toEqual({ email: "admin@alnoor.example", password: "Demo-Pass-2026" });
    // The device remembers the whole e-mail.
    expect(localStorage.getItem("erp.lastEmail")).toBe("admin@alnoor.example");
  });

  it("on the team's sign-in address, typing @ signs in with the address as typed", async () => {
    window.history.replaceState(null, "", "/?domain=alnoor.example");
    const calls = mockFetch(signedOut());
    view = await render(<App language="en" />);
    await settle();
    const email = view.container.querySelector<HTMLInputElement>('input[name="email"]')!;
    setInput(email, "auditor@outside.example");
    expect(view.container.querySelector("#email-domain")).toBeNull();
    setInput(view.container.querySelector<HTMLInputElement>('input[name="password"]')!, "Demo-Pass-2026");
    await submit(view.container);
    await settle();
    expect(calls.find((c) => c.url === "/api/auth/sign-in")!.body).toEqual({ email: "auditor@outside.example", password: "Demo-Pass-2026" });
  });

  it("on the team's sign-in address, a remembered e-mail of the team shows whole with the password focused, and signs in as itself", async () => {
    window.history.replaceState(null, "", "/?domain=alnoor.example");
    localStorage.setItem("erp.lastEmail", "admin@alnoor.example");
    const calls = mockFetch(signedOut());
    view = await render(<App language="en" />);
    await settle();
    expect(view.container.querySelector<HTMLInputElement>('input[name="email"]')!.value).toBe("admin@alnoor.example");
    // The domain is not shown a second time after an address that already has one.
    expect(view.container.querySelector("#email-domain")).toBeNull();
    expect(document.activeElement).toBe(view.container.querySelector('input[name="password"]'));
    setInput(view.container.querySelector<HTMLInputElement>('input[name="password"]')!, "Demo-Pass-2026");
    await submit(view.container);
    await settle();
    expect(calls.find((c) => c.url === "/api/auth/sign-in")!.body).toEqual({ email: "admin@alnoor.example", password: "Demo-Pass-2026" });
  });

  it("on the team's sign-in address, typing the whole e-mail moves on to the password, and the note says so first", async () => {
    window.history.replaceState(null, "", "/?domain=alnoor.example");
    const calls = mockFetch(signedOut());
    view = await render(<App language="en" />);
    await settle();
    const email = view.container.querySelector<HTMLInputElement>('input[name="email"]')!;
    const password = view.container.querySelector<HTMLInputElement>('input[name="password"]')!;
    expect(view.container.querySelector("#email-moves-on")!.textContent).toBe("Typing your whole address moves on to the password.");
    expect(email.getAttribute("aria-describedby")).toBe("email-domain email-moves-on");
    // Named by its label alone, not by the domain or the note inside the label.
    expect(document.getElementById(email.getAttribute("aria-labelledby")!)!.textContent).toBe("E-mail");
    setInput(email, "admin@alnoor.exampl");
    expect(document.activeElement).toBe(email);
    setInput(email, "admin@alnoor.example");
    expect(document.activeElement).toBe(password);
    expect(view.container.querySelector(".field-error")).toBeNull();
    setInput(password, "Demo-Pass-2026");
    await submit(view.container);
    await settle();
    expect(calls.find((c) => c.url === "/api/auth/sign-in")!.body).toEqual({ email: "admin@alnoor.example", password: "Demo-Pass-2026" });
  });

  it("after moving on, Backspace in the empty password goes back to the end of the e-mail", async () => {
    window.history.replaceState(null, "", "/?domain=alnoor.example");
    mockFetch(signedOut());
    view = await render(<App language="ar" />);
    await settle();
    expect(view.container.querySelector("#email-moves-on")!.textContent).toBe("كتابة عنوانك كاملًا تنقلك إلى كلمة المرور.");
    const email = view.container.querySelector<HTMLInputElement>('input[name="email"]')!;
    const password = view.container.querySelector<HTMLInputElement>('input[name="password"]')!;
    setInput(email, "admin@alnoor.example");
    expect(document.activeElement).toBe(password);
    const backspace = new KeyboardEvent("keydown", { key: "Backspace", bubbles: true, cancelable: true });
    act(() => {
      password.dispatchEvent(backspace);
    });
    expect(backspace.defaultPrevented).toBe(true);
    expect(document.activeElement).toBe(email);
    expect(email.selectionStart).toBe("admin@alnoor.example".length);
    // A Backspace that was not after moving on stays an ordinary key in the password field.
    password.focus();
    const again = new KeyboardEvent("keydown", { key: "Backspace", bubbles: true, cancelable: true });
    act(() => {
      password.dispatchEvent(again);
    });
    expect(again.defaultPrevented).toBe(false);
    expect(document.activeElement).toBe(password);
  });

  it("after moving on, a Tab or Enter pressed by habit is absorbed once, so it neither skips the password nor sends the form", async () => {
    window.history.replaceState(null, "", "/?domain=alnoor.example");
    const calls = mockFetch(signedOut());
    view = await render(<App language="en" />);
    await settle();
    const email = view.container.querySelector<HTMLInputElement>('input[name="email"]')!;
    const password = view.container.querySelector<HTMLInputElement>('input[name="password"]')!;
    const key = (target: HTMLElement, init: KeyboardEventInit) => {
      const event = new KeyboardEvent("keydown", { bubbles: true, cancelable: true, ...init });
      act(() => {
        target.dispatchEvent(event);
      });
      return event;
    };
    setInput(email, "admin@alnoor.example");
    expect(document.activeElement).toBe(password);
    expect(key(password, { key: "Tab" }).defaultPrevented).toBe(true);
    // Only the very next key: a second Tab is the person's own move.
    expect(key(password, { key: "Tab" }).defaultPrevented).toBe(false);

    password.focus();
    setInput(email, "admin@alnoor.exampl");
    email.focus();
    setInput(email, "admin@alnoor.example");
    expect(document.activeElement).toBe(password);
    expect(key(password, { key: "Enter" }).defaultPrevented).toBe(true);
    await settle();
    expect(calls.some((c) => c.url === "/api/auth/sign-in")).toBe(false);
    expect(view.container.querySelector(".field-error")).toBeNull();
    // Shift+Tab goes back as usual, and a key typed first ends the absorbing.
    setInput(email, "admin@alnoor.exampl");
    email.focus();
    setInput(email, "admin@alnoor.example");
    expect(key(password, { key: "Tab", shiftKey: true }).defaultPrevented).toBe(false);
    setInput(email, "admin@alnoor.exampl");
    email.focus();
    setInput(email, "admin@alnoor.example");
    key(password, { key: "D" });
    setInput(password, "D");
    expect(key(password, { key: "Enter" }).defaultPrevented).toBe(false);
  });

  it("does not move on while the password already holds text, nor for another domain, nor without the team's address", async () => {
    window.history.replaceState(null, "", "/?domain=alnoor.example");
    mockFetch(signedOut());
    view = await render(<App language="en" />);
    await settle();
    let email = view.container.querySelector<HTMLInputElement>('input[name="email"]')!;
    let password = view.container.querySelector<HTMLInputElement>('input[name="password"]')!;
    setInput(email, "admin@alnoor.example.ae");
    expect(document.activeElement).toBe(email);
    setInput(password, "Demo-Pass-2026");
    email.focus();
    setInput(email, "admin@alnoor.example");
    expect(document.activeElement).toBe(email);
    view.unmount();

    window.history.replaceState(null, "", "/");
    view = await render(<App language="en" />);
    await settle();
    email = view.container.querySelector<HTMLInputElement>('input[name="email"]')!;
    password = view.container.querySelector<HTMLInputElement>('input[name="password"]')!;
    expect(view.container.querySelector("#email-moves-on")).toBeNull();
    setInput(email, "admin@alnoor.example");
    expect(document.activeElement).toBe(email);
  });

  it("on the plain address, a device that signed in before moves on once a whole address of that workspace is typed, and says so first", async () => {
    // A password sign-in from the plain address teaches the device the workspace's domain.
    const calls = mockFetch(signedOut());
    view = await render(<App language="en" />);
    await settle();
    let email = view.container.querySelector<HTMLInputElement>('input[name="email"]')!;
    let password = view.container.querySelector<HTMLInputElement>('input[name="password"]')!;
    expect(view.container.querySelector("#email-moves-on")).toBeNull();
    setInput(email, "admin@alnoor.example");
    expect(document.activeElement).toBe(email);
    setInput(password, "Demo-Pass-2026");
    await submit(view.container);
    await settle();
    expect(calls.some((c) => c.url === "/api/auth/sign-in")).toBe(true);
    view.unmount();
    // The next person at the shared PC, after the Sign out button (the e-mail is forgotten).
    localStorage.removeItem("erp.lastEmail");
    expect(localStorage.getItem("erp.signInDomains")).not.toMatch(/alnoor|admin|@/);

    for (const language of ["en", "ar"] as const) {
      view = await render(<App language={language} />);
      await settle();
      email = view.container.querySelector<HTMLInputElement>('input[name="email"]')!;
      password = view.container.querySelector<HTMLInputElement>('input[name="password"]')!;
      expect(document.activeElement).toBe(email);
      expect(view.container.querySelector("#email-moves-on")!.textContent).toBe(
        language === "en"
          ? "On this device, typing a whole address of a workspace you signed in to here moves on to the password."
          : "على هذا الجهاز، كتابة عنوان كامل لمساحة عمل سجّلت الدخول إليها هنا تنقلك إلى كلمة المرور.",
      );
      expect(email.getAttribute("aria-describedby")).toBe("email-moves-on");
      setInput(email, "sara@alnoor.exampl");
      expect(document.activeElement).toBe(email);
      setInput(email, "sara@alnoor.example");
      expect(document.activeElement).toBe(password);
      view.unmount();
    }

    // Another workspace's address, one that extends the domain, and a password already typed do not move on.
    view = await render(<App language="en" />);
    await settle();
    email = view.container.querySelector<HTMLInputElement>('input[name="email"]')!;
    password = view.container.querySelector<HTMLInputElement>('input[name="password"]')!;
    setInput(email, "sara@gulfsteel.example");
    expect(document.activeElement).toBe(email);
    setInput(email, "sara@alnoor.example.ae");
    expect(document.activeElement).toBe(email);
    setInput(password, "Demo-Pass-2026");
    email.focus();
    setInput(email, "sara@alnoor.example");
    expect(document.activeElement).toBe(email);
    // Sent as typed: the whole address, the domain not added again.
    await submit(view.container);
    await settle();
    expect(calls.filter((c) => c.url === "/api/auth/sign-in").at(-1)!.body).toEqual({ email: "sara@alnoor.example", password: "Demo-Pass-2026" });
  });

  it("shows and hides the password from a button after the field, keeping the focus in the field, in both languages", async () => {
    mockFetch(signedOut());
    view = await render(<App language="ar" />);
    await settle();
    const password = view.container.querySelector<HTMLInputElement>('input[name="password"]')!;
    const reveal = view.container.querySelector<HTMLButtonElement>("button.signin-reveal")!;
    expect(password.type).toBe("password");
    expect(reveal.getAttribute("aria-label")).toBe("إظهار كلمة المرور");
    expect(reveal.textContent).toBe("إظهار");
    await act(async () => reveal.click());
    expect(password.type).toBe("text");
    expect(document.activeElement).toBe(password);
    expect(reveal.getAttribute("aria-label")).toBe("إخفاء كلمة المرور");
    await act(async () => reveal.click());
    expect(password.type).toBe("password");
    // The field's own label names only the field, so the button does not change its name.
    expect(view.container.querySelector('label[for="signin-password"]')!.textContent).toBe("كلمة المرور");
  });

  it("says Caps Lock is on while typing the password with it on, and stops saying it once it is off", async () => {
    mockFetch(signedOut());
    view = await render(<App language="en" />);
    await settle();
    const password = view.container.querySelector<HTMLInputElement>('input[name="password"]')!;
    const key = (capsLock: boolean) =>
      act(async () => {
        const event = new KeyboardEvent("keydown", { key: "a", bubbles: true });
        Object.defineProperty(event, "getModifierState", { value: (name: string) => name === "CapsLock" && capsLock });
        password.dispatchEvent(event);
      });
    await key(true);
    expect(view.container.querySelector("#caps-lock")!.textContent).toBe("Caps Lock is on.");
    expect(password.getAttribute("aria-describedby")).toContain("caps-lock");
    await key(false);
    expect(view.container.querySelector("#caps-lock")).toBeNull();
  });

  it("ignores an address whose domain is not a host name", async () => {
    window.history.replaceState(null, "", "/?domain=%3Cscript%3E.example");
    mockFetch(signedOut());
    view = await render(<App language="en" />);
    await settle();
    expect(view.container.querySelector("#email-domain")).toBeNull();
    expect(view.container.querySelector<HTMLInputElement>('input[name="email"]')!.type).toBe("email");
  });
});

describe("shell", () => {
  it("offers only granted screens and refuses an address the roles do not allow", async () => {
    window.history.replaceState(null, "", "/identity/roles");
    mockFetch((_m, url) => (url === "/api/auth/session" ? { status: 200, body: session } : { status: 200, body: { items: [], total: 0 } }));
    view = await render(<App language="en" />);
    await settle();
    expect(view.container.querySelector("nav")!.textContent).toBe("Users");
    expect(view.container.textContent).toContain("No access");
  });
});
