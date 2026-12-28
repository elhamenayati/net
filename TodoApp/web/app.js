const form = document.getElementById("add-form");
const titleInput = document.getElementById("title");
const list = document.getElementById("list");
const empty = document.getElementById("empty");
const errorBox = document.getElementById("error");
const who = document.getElementById("who");

// Calls the backend and returns the decoded JSON (or null if there is none).
async function api(method, path, body) {
  const res = await fetchSignedIn(path, {
    method,
    headers: body ? { "Content-Type": "application/json" } : {},
    body: body ? JSON.stringify(body) : undefined,
  });
  if (res.status === 204) return null;
  const data = await res.json();
  if (!res.ok) throw new Error(data.error);
  return data;
}

function renderTodo(todo) {
  const li = document.createElement("li");
  li.className = todo.done ? "done" : "";

  const checkbox = document.createElement("input");
  checkbox.type = "checkbox";
  checkbox.checked = todo.done;
  checkbox.addEventListener("change", () =>
    run(() => api("PUT", `/api/todos/${todo.id}`, { done: checkbox.checked })));

  // textContent (not innerHTML) so a title can never inject HTML.
  const title = document.createElement("span");
  title.textContent = todo.title;

  const label = document.createElement("label");
  label.append(checkbox, title);

  const remove = document.createElement("button");
  remove.type = "button";
  remove.textContent = "Delete";
  remove.setAttribute("aria-label", `Delete ${todo.title}`);
  remove.addEventListener("click", () =>
    run(() => api("DELETE", `/api/todos/${todo.id}`)));

  li.append(label, remove);
  if (session) li.append(renderFiles(todo)); // files need QloudOS
  return li;
}

async function refresh() {
  const todos = await api("GET", "/api/todos");
  list.replaceChildren(...todos.map(renderTodo));
  empty.hidden = todos.length > 0;
  form.hidden = false;
  who.textContent = session ? `Signed in as ${session.name}` : "";
  who.hidden = !session;
}

// Runs an action, reloads the list, and shows any error on the page.
async function run(action) {
  errorBox.hidden = true;
  notice.hidden = true;
  try {
    await action();
    await refresh();
  } catch (err) {
    errorBox.textContent = err instanceof QloudosError ? err.message : `Something went wrong: ${err.message}`;
    if (!session) who.hidden = true;
    errorBox.hidden = false;
  }
}

form.addEventListener("submit", (event) => {
  event.preventDefault();
  run(async () => {
    await api("POST", "/api/todos", { title: titleInput.value });
    form.reset();
  });
});

run(async () => {});
