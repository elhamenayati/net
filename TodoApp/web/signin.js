// Signs the person in through the QloudOS desktop, which shows this page in a
// frame. The session is kept in these variables only: an app that QloudOS hosts
// has no cookies and no browser storage.
let settings = null; // what the server says about sign-in, once it is known
let desktop = null; // sends a request to the desktop, once it has answered
let session = null; // { token, name }
let signingIn = null; // the sign-in that is running now, if any

// An error whose message is meant for the person as it is. "code" is the
// desktop's own name for it, if it came from there.
class QloudosError extends Error {
  constructor(message, code) {
    super(message);
    this.code = code;
  }
}

// Like fetch, but as the signed-in person. Signs them in first where needed,
// and once more where the session has run out.
async function fetchSignedIn(path, options) {
  settings ??= await answerOf(await fetch("/session"));
  if (settings.desktop === null) return fetch(path, options); // sign-in is off

  if (!session) await signIn();
  const res = await send();
  if (res.status !== 401) return res;

  await signIn();
  return send();

  function send() {
    const headers = { ...options.headers, Authorization: `Bearer ${session.token}` };
    return fetch(path, { ...options, headers });
  }
}

// Several requests at the same time share one sign-in.
function signIn() {
  signingIn ??= startSignIn().finally(() => { signingIn = null; });
  return signingIn;
}

async function startSignIn() {
  desktop ??= await connectToDesktop(settings.desktop);
  const { attempt, challenge } = await answerOf(await post("/session/begin"));
  const { code } = await desktop("auth.code", { codeChallenge: challenge });
  session = await answerOf(await post("/session/complete", { attempt, code }));
}

function post(path, body) {
  return fetch(path, {
    method: "POST",
    headers: body ? { "Content-Type": "application/json" } : {},
    body: body ? JSON.stringify(body) : undefined,
  });
}

async function answerOf(res) {
  const data = await res.json();
  if (!res.ok) throw new QloudosError(data.error);
  return data;
}

// Says hello to the desktop and waits for its welcome, which brings a private
// channel. Only the company's own desktop is believed (desktopOrigin): another
// site could otherwise sign the person in as somebody else.
function connectToDesktop(desktopOrigin) {
  const channel = "qloudos-app-bridge";

  return new Promise((resolve, reject) => {
    if (window.parent === window) {
      reject(new QloudosError("Open this app in QloudOS."));
      return;
    }

    const timer = setTimeout(() => {
      window.removeEventListener("message", onMessage);
      reject(new QloudosError("QloudOS did not answer. Please open the app again."));
    }, 10_000);

    function onMessage(event) {
      if (event.source !== window.parent || event.origin !== desktopOrigin) return;
      if (event.data?.channel !== channel || event.data.type !== "welcome" || !event.ports[0]) return;
      clearTimeout(timer);
      window.removeEventListener("message", onMessage);
      const request = requestsOn(event.ports[0]);
      request("ready").catch(() => {}); // only tells the desktop that the page is there
      resolve(request);
    }

    window.addEventListener("message", onMessage);
    window.parent.postMessage({ channel, type: "hello", version: 1 }, "*");
  });
}

const refusals = {
  app_not_granted: "You have not been given this app in QloudOS.",
  custom_app_not_live: "This app is switched off in QloudOS.",
  rate_limited: "Too many requests. Please wait a minute and try again.",
  scope_not_approved: "An administrator has not approved this for the app yet.",
  upload_not_allowed: "You may not upload files in QloudOS.",
  mail_not_allowed: "You may not write mail in QloudOS, or you have no mailbox there.",
  busy: "Another QloudOS window is already open. Please close it first.",
};

// Returns a function that sends one request to the desktop and waits for its
// answer: ten seconds, or as long as it takes where the person has to choose.
function requestsOn(port) {
  const waiting = new Map();
  let lastId = 0;

  port.onmessage = ({ data }) => {
    waiting.get(data.id)?.(data);
    waiting.delete(data.id);
  };

  return (method, params = {}, { waitsForPerson = false } = {}) => new Promise((resolve, reject) => {
    const id = String(++lastId);
    const timer = waitsForPerson ? null : setTimeout(() => {
      waiting.delete(id);
      reject(new QloudosError("QloudOS did not answer. Please open the app again."));
    }, 10_000);
    waiting.set(id, (answer) => {
      clearTimeout(timer);
      if (answer.ok) resolve(answer.result);
      else reject(new QloudosError(refusals[answer.error?.code] ?? "QloudOS could not do this.", answer.error?.code));
    });
    port.postMessage({ id, method, params });
  });
}
