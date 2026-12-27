"use strict";

const notesPanel = (() => {
  const key = "kutei.notes";
  const panel = $("#notesPanel"), input = $("#noteInput"), saveButton = $("#noteSave");
  const rows = $("#noteList"), confirm = $("#noteConfirm"), footer = $("body > footer");
  let items = [], editingId = null, originalText = "";

  function save(next) {
    try {
      localStorage.setItem(key, JSON.stringify(next));
      items = next;
      return true;
    } catch {
      handle({ type: "error", message: "便签未保存，请检查本地存储空间" });
      return false;
    }
  }

  function load() {
    const raw = localStorage.getItem(key);
    if (raw !== null) {
      items = JSON.parse(raw);
      return;
    }
    const text = JSON.parse(localStorage.getItem("kutei.note")) || "";
    items = text.trim() ? [{ id: crypto.randomUUID(), text, done: false, pinned: true }] : [];
    if (items.length) save(items);
  }

  function compose(item = null) {
    editingId = item?.id ?? null;
    input.value = originalText = item?.text || "";
    input.placeholder = item ? "留空保留原文" : "记点什么…";
    input.ariaLabel = item ? "编辑便签" : "新建便签";
    saveButton.firstChild.textContent = item ? "完成" : "记下";
    saveButton.disabled = !item;
    render();
  }

  input.oninput = () => {
    // 清空新草稿时直接丢弃。已有便签只能通过删除确认移除。
    const text = input.value.trim() ? input.value : originalText;
    saveButton.disabled = !text;
    if (!text) {
      if (editingId && save(items.filter(item => item.id !== editingId))) editingId = null;
    } else if (!editingId) {
      const item = { id: crypto.randomUUID(), text, done: false, pinned: false };
      if (save([item, ...items])) {
        editingId = item.id;
        $("#noteEmpty")?.remove();
      } else saveButton.disabled = true;
    } else {
      saveButton.disabled = !save(items.map(n => n.id === editingId ? { ...n, text } : n));
    }
  };

  saveButton.onclick = () => {
    query.value = "";
    compose();
    rows.scrollTop = 0;
    input.focus();
  };
  input.onkeydown = event => {
    if (event.isComposing || event.key !== "Enter" || event.shiftKey) return;
    event.preventDefault();
    saveButton.click();
  };

  function makeNote(item) {
    const row = $("#noteTemplate").content.firstElementChild.cloneNode(true);
    row.dataset.id = item.id;
    const done = row.querySelector(".noteDone"), pin = row.querySelector(".notePin");
    done.setAttribute("aria-checked", item.done);
    done.title = done.ariaLabel = item.done ? "标为未完成" : "标为完成";
    done.onclick = () => {
      if (save(items.map(n => n.id === item.id ? { ...n, done: !n.done } : n))) render();
    };
    row.querySelector(".noteText span").textContent = item.text;
    row.querySelector(".noteText").onclick = () => {
      compose(item);
      input.focus();
    };
    pin.setAttribute("aria-pressed", item.pinned);
    pin.title = pin.ariaLabel = item.pinned ? "取消桌面显示" : "显示在桌面";
    pin.onclick = () => {
      if (save(items.map(n => ({ ...n, pinned: n.id === item.id && !item.pinned })))) render();
    };
    row.querySelector(".noteDelete").onclick = () => {
      confirm.querySelector("[value=clear]").onclick = () => {
        if (save(items.filter(n => n.id !== item.id))) render();
      };
      confirm.showModal();
    };
    return row;
  }

  function render() {
    const term = query.value.trim().toLowerCase();
    const results = items.filter(item => item.id !== editingId && item.text.toLowerCase().includes(term));
    rows.replaceChildren(...results.map(makeNote));
    $("#noteCount").textContent = results.length + " 条" + (term ? "匹配" : "便签");
    if (!results.length && (term || !editingId)) {
      const empty = document.createElement("div");
      empty.id = "noteEmpty";
      empty.textContent = term ? "没有匹配的便签" : "还没有便签";
      rows.append(empty);
    }
  }

  query.addEventListener("input", () => {
    if (!panel.hidden) {
      compose();
      rows.scrollTop = 0;
    }
  });
  confirm.onkeydown = event => event.stopPropagation();
  document.addEventListener("keydown", event => {
    if (panel.hidden || event.isComposing || !event.ctrlKey || event.key.toLowerCase() !== "f") return;
    event.preventDefault();
    query.focus();
    query.select();
  });
  window.addEventListener("storage", event => {
    if (panel.hidden || event.key !== key) return;
    load();
    compose(items.find(n => n.id === editingId));
  });

  return {
    show(editPinned = false) {
      main.hidden = footer.hidden = true;
      panel.hidden = false;
      query.ariaLabel = query.placeholder = "筛选便签";
      try {
        load();
        input.disabled = false;
        compose(editPinned ? items.find(item => item.pinned) : null);
        rows.scrollTop = 0;
        input.focus();
      } catch {
        input.disabled = true;
        handle({ type: "error", message: "无法读取本地便签" });
      }
    },
    hide() {
      if (panel.hidden) return;
      if (confirm.open) confirm.close("cancel");
      panel.hidden = true;
      main.hidden = footer.hidden = false;
      query.ariaLabel = "搜索";
      rows.replaceChildren();
      input.value = "";
      editingId = null;
      items = [];
    }
  };
})();
