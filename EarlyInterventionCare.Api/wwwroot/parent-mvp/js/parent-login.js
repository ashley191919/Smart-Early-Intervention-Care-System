"use strict";
// All parent login links use the server Email flow. No local OTP or demo login.
window.EarlyCareParentOtp.mount(window, document);
const loginHelp = document.querySelector("#parent-login-help");
document.querySelector("#parent-open-faq")?.addEventListener("click", () => loginHelp?.showModal());
loginHelp?.querySelectorAll("[data-close-login-help]").forEach(button =>
 button.addEventListener("click", () => loginHelp.close()));
