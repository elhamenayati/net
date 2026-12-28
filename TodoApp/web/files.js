// Files from QFiles on a todo, sharing them in the Communicator, and writing a
// mail about them. The app keeps only a file's id and name: QloudOS keeps the
// file and decides who may open it.
const share = document.getElementById("share");
const shareFile = document.getElementById("share-file");
const shareSearch = document.getElementById("share-search");
const shareList = document.getElementById("share-list");
const shareText = document.getElementById("share-text");
const shareError = document.getElementById("share-error");
const shareSend = document.getElementById("share-send");
const notice = document.getElementById("notice");

let sharing = null; // the todo and the file the window is open for
let searchTimer = null;
let lastSearch = 0;

function renderFiles(todo) {
  const row = document.createElement("div");
  row.className = "files";

  for (const file of todo.files) {
    const name = document.createElement("span");
    name.textContent = file.name;

    const item = document.createElement("div");
    item.className = "file";
    item.append(
      name,
      smallButton("Share in Communicator", `Share ${file.name} in Communicator`, () => openShare(todo, file)),
      smallButton("Send by mail", `Send ${file.name} by mail`, () => writeMail(file)),
      smallButton("Remove", `Remove ${file.name}`, () =>
        run(() => api("DELETE", `/api/todos/${todo.id}/files/${file.id}`))),
    );
    row.append(item);
  }

  row.append(
    smallButton("Attach from QFiles", `Attach a file from QFiles to ${todo.title}`, () => attach(todo, "files.pick")),
    smallButton("Upload a file", `Upload a file to ${todo.title}`, () => attach(todo, "files.upload")),
  );
  return row;
}

function smallButton(text, label, onClick) {
  const button = document.createElement("button");
  button.type = "button";
  button.textContent = text;
  button.setAttribute("aria-label", label);
  button.addEventListener("click", onClick);
  return button;
}

// Opens the desktop's own window to choose or upload files, and attaches them.
function attach(todo, method) {
  return run(async () => {
    for (const file of await chooseFiles(method)) {
      await api("POST", `/api/todos/${todo.id}/files`, { fileId: String(file.id) });
    }
  });
}

async function chooseFiles(method) {
  try {
    const result = await desktop(method, {}, { waitsForPerson: true });
    // QloudOS's documentation does not say if the list is wrapped.
    return Array.isArray(result) ? result : result.files;
  } catch (err) {
    if (err.code === "cancelled") return [];
    throw err;
  }
}

// Opens QloudOS's mail window, filled in. An app cannot attach a file to a
// mail, so the person does that there, and sends the mail.
function writeMail(file) {
  return run(async () => {
    const name = file.name.replace(/\s+/g, " "); // a subject is one line
    await desktop("mail.compose", { subject: name, text: `Please find the file "${name}" attached.` });
    notice.textContent = `The mail is open in QloudOS. Attach "${name}" from QFiles there before you send it.`;
    notice.hidden = false;
  });
}

function openShare(todo, file) {
  sharing = { todo, file };
  shareFile.textContent = file.name;
  shareSearch.value = "";
  shareText.value = "";
  shareError.hidden = true;
  shareList.replaceChildren();
  share.showModal();
  searchDestinations();
}

async function searchDestinations() {
  const search = ++lastSearch;
  try {
    const found = await api("GET", `/api/chat/destinations?search=${encodeURIComponent(shareSearch.value)}`);
    if (search !== lastSearch) return; // the person has typed more since
    shareList.replaceChildren(...found.map(renderDestination));
    if (found.length === 0) shareList.textContent = "Nobody found.";
  } catch (err) {
    if (search === lastSearch) showShareError(err);
  }
}

function renderDestination({ type, id, name }) {
  const radio = document.createElement("input");
  radio.type = "radio";
  radio.name = "to";
  radio.required = true;
  Object.assign(radio.dataset, { type, id, name });

  const title = document.createElement("span");
  title.textContent = name;

  const kind = document.createElement("small");
  kind.textContent = type === "group" ? "Group" : "Person";

  const label = document.createElement("label");
  label.append(radio, title, kind);

  const li = document.createElement("li");
  li.append(label);
  return li;
}

function showShareError(err) {
  shareError.textContent = err.message;
  shareError.hidden = false;
}

shareSearch.addEventListener("input", () => {
  clearTimeout(searchTimer);
  searchTimer = setTimeout(searchDestinations, 300);
});

document.getElementById("share-cancel").addEventListener("click", () => share.close());

document.getElementById("share-form").addEventListener("submit", async (event) => {
  event.preventDefault();
  const chosen = shareList.querySelector("input:checked");
  if (!chosen) return;

  const { todo, file } = sharing;
  const { type, id, name } = chosen.dataset;
  shareError.hidden = true;
  shareSend.disabled = true; // so that two clicks do not send it twice
  try {
    await api("POST", `/api/todos/${todo.id}/files/${file.id}/share`, { type, id, text: shareText.value });
    share.close();
    notice.textContent = `Shared ${file.name} with ${name}.`;
    notice.hidden = false;
  } catch (err) {
    showShareError(err);
  } finally {
    shareSend.disabled = false;
  }
});
