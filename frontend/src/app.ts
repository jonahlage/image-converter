// API_BASE: reads from a global set by the hosting page, or falls back to localhost for development
const API_BASE = (window as any).__API_BASE__ || "http://localhost:5000/image-converter";

interface ConversionState {
  files: File[];
  activeIndex: number;
  originalPreviewUrl: string | null;
  convertedBlobUrl: string | null;
  convertedFileName: string | null;
  isConverting: boolean;
  conversionTimeMs: number | null;
}

const state: ConversionState = {
  files: [],
  activeIndex: 0,
  originalPreviewUrl: null,
  convertedBlobUrl: null,
  convertedFileName: null,
  isConverting: false,
  conversionTimeMs: null,
};

function $(id: string): HTMLElement {
  return document.getElementById(id)!;
}

function activeFile(): File | null {
  return state.files[state.activeIndex] ?? null;
}

function init(): void {
  const dropzone = $("dropzone");
  const fileInput = $("fileInput") as HTMLInputElement;
  const convertBtn = $("convertBtn") as HTMLButtonElement;
  const downloadBtn = $("downloadBtn") as HTMLButtonElement;
  const downloadAllBtn = $("downloadAllBtn") as HTMLButtonElement;
  const clearBtn = $("clearBtn") as HTMLButtonElement;
  const formatSelect = $("formatSelect") as HTMLSelectElement;
  const qualityInput = $("qualityInput") as HTMLInputElement;
  const losslessInput = $("losslessInput") as HTMLInputElement;

  dropzone.addEventListener("dragover", (e: Event) => {
    e.preventDefault();
    dropzone.classList.add("dragover");
  });

  dropzone.addEventListener("dragleave", () => {
    dropzone.classList.remove("dragover");
  });

  dropzone.addEventListener("drop", (e: Event) => {
    e.preventDefault();
    dropzone.classList.remove("dragover");
    const dt = (e as DragEvent).dataTransfer;
    if (dt?.files.length) {
      addFiles(Array.from(dt.files));
    }
  });

  dropzone.addEventListener("click", () => fileInput.click());

  fileInput.addEventListener("change", () => {
    if (fileInput.files?.length) {
      addFiles(Array.from(fileInput.files));
    }
    fileInput.value = "";
  });

  formatSelect.addEventListener("change", syncQualityControls);
  qualityInput.addEventListener("input", () => {
    $("qualityValue").textContent = qualityInput.value;
  });
  losslessInput.addEventListener("change", syncQualityControls);
  syncQualityControls();

  convertBtn.addEventListener("click", convert);
  downloadBtn.addEventListener("click", download);
  downloadAllBtn.addEventListener("click", () => {
    void downloadAll();
  });
  clearBtn.addEventListener("click", clear);
}

function usesQuality(format: string): boolean {
  return format === "1" || format === "2";
}

function syncQualityControls(): void {
  const format = ($("formatSelect") as HTMLSelectElement).value;
  const lossless = ($("losslessInput") as HTMLInputElement).checked && format === "2";
  $("qualityGroup").hidden = !usesQuality(format) || lossless;
  $("losslessGroup").hidden = format !== "2";
  ($("qualityInput") as HTMLInputElement).disabled = lossless;
  $("qualityValue").textContent = ($("qualityInput") as HTMLInputElement).value;
}

function buildQuery(): string {
  const outputFormat = ($("formatSelect") as HTMLSelectElement).value;
  const params = new URLSearchParams();
  params.set("outputFormat", outputFormat);
  if (usesQuality(outputFormat)) {
    const lossless = ($("losslessInput") as HTMLInputElement).checked && outputFormat === "2";
    if (lossless) params.set("lossless", "true");
    else params.set("quality", ($("qualityInput") as HTMLInputElement).value || "85");
  }
  const resizeWidth = ($("widthInput") as HTMLInputElement).value;
  const resizeHeight = ($("heightInput") as HTMLInputElement).value;
  params.set(
    "stripMetadata",
    ($("stripMetadataInput") as HTMLInputElement).checked ? "true" : "false");
  if (resizeWidth) params.set("resizeWidth", resizeWidth);
  if (resizeHeight) params.set("resizeHeight", resizeHeight);
  return params.toString();
}

function addFiles(incoming: File[]): void {
  if (incoming.length === 0) return;
  const wasEmpty = state.files.length === 0;
  state.files.push(...incoming);
  if (wasEmpty) state.activeIndex = 0;
  renderFileList();
  showActiveFile();
  const count = state.files.length;
  $("status").textContent = count === 1
    ? `Loaded "${state.files[0].name}" — choose a format and click Convert`
    : `Loaded ${count} images. Convert previews the selected file, or Download all as a zip.`;
  $("status").className = "status info";
}

function selectFile(index: number): void {
  if (index < 0 || index >= state.files.length || index === state.activeIndex) return;
  state.activeIndex = index;
  renderFileList();
  showActiveFile();
}

function removeFile(index: number): void {
  state.files.splice(index, 1);
  if (state.files.length === 0) {
    clear();
    return;
  }
  if (state.activeIndex >= state.files.length) state.activeIndex = state.files.length - 1;
  else if (index < state.activeIndex) state.activeIndex -= 1;
  renderFileList();
  showActiveFile();
}

function renderFileList(): void {
  const list = $("fileList");
  list.replaceChildren();
  const downloadAllBtn = $("downloadAllBtn") as HTMLButtonElement;
  if (state.files.length === 0) {
    list.hidden = true;
    downloadAllBtn.disabled = true;
    return;
  }

  list.hidden = false;
  downloadAllBtn.disabled = state.isConverting;
  state.files.forEach((file, index) => {
    const item = document.createElement("li");
    const chip = document.createElement("button");
    chip.type = "button";
    chip.className = "file-chip" + (index === state.activeIndex ? " active" : "");
    chip.textContent = file.name || "image";
    chip.addEventListener("click", () => selectFile(index));

    const remove = document.createElement("button");
    remove.type = "button";
    remove.className = "file-remove";
    remove.textContent = "×";
    remove.setAttribute("aria-label", `Remove ${file.name || "image"}`);
    remove.addEventListener("click", () => removeFile(index));

    item.append(chip, remove);
    list.append(item);
  });
}

function showActiveFile(): void {
  const file = activeFile();
  if (!file) return;

  if (state.originalPreviewUrl) URL.revokeObjectURL(state.originalPreviewUrl);
  if (state.convertedBlobUrl) URL.revokeObjectURL(state.convertedBlobUrl);

  state.originalPreviewUrl = URL.createObjectURL(file);
  state.convertedBlobUrl = null;
  state.convertedFileName = null;
  state.conversionTimeMs = null;

  const origImg = $("originalImage") as HTMLImageElement;
  origImg.src = state.originalPreviewUrl;
  origImg.style.display = "block";
  $("originalPlaceholder").style.display = "none";

  const ext = file.name.split(".").pop()?.toUpperCase() || "?";
  $("originalInfo").textContent = `${file.name} — ${ext} — ${formatBytes(file.size)}`;

  ($("convertedImage") as HTMLImageElement).style.display = "none";
  $("convertedPlaceholder").style.display = "flex";
  ($("convertedPlaceholder") as HTMLElement).innerHTML =
    `<span class="placeholder-icon">🖼️</span><span>Converted image will appear here</span>`;
  $("convertedInfo").textContent = "Waiting for conversion...";
  hideSizeCompare();
  ($("downloadBtn") as HTMLButtonElement).disabled = true;
  ($("convertBtn") as HTMLButtonElement).disabled = false;
}

async function convert(): Promise<void> {
  const file = activeFile();
  if (!file || state.isConverting) return;

  const convertBtn = $("convertBtn") as HTMLButtonElement;
  const outputFormat = ($("formatSelect") as HTMLSelectElement).value;
  const url = `${API_BASE}/local/convert?${buildQuery()}`;

  const formData = new FormData();
  formData.append("file", file);

  state.isConverting = true;
  setBusy(true, "Converting...");
  convertBtn.textContent = "Converting...";

  const startTime = performance.now();

  try {
    const response = await fetch(url, {
      method: "POST",
      body: formData,
    });

    const elapsed = performance.now() - startTime;
    state.conversionTimeMs = Math.round(elapsed);

    if (!response.ok) {
      const err = await response.json();
      throw new Error(err.error || `HTTP ${response.status}`);
    }

    const blob = await response.blob();
    const fileName = fileNameFromDisposition(response.headers.get("content-disposition")) ?? "converted";

    if (state.convertedBlobUrl) URL.revokeObjectURL(state.convertedBlobUrl);

    state.convertedBlobUrl = URL.createObjectURL(blob);
    state.convertedFileName = fileName;

    const convImg = $("convertedImage") as HTMLImageElement;

    const nonPreviewFormats = ["3", "4"]; // Bmp=3, Tiff=4
    if (nonPreviewFormats.includes(outputFormat)) {
      convImg.style.display = "none";
      $("convertedPlaceholder").style.display = "flex";
      ($("convertedPlaceholder") as HTMLElement).innerHTML =
        `<span class="placeholder-icon">✅</span><span>Converted to ${fileName}</span><span style="font-size:0.85rem;opacity:0.6;">Browser can't preview this format — use Download</span>`;
    } else {
      convImg.src = state.convertedBlobUrl;
      convImg.style.display = "block";
      $("convertedPlaceholder").style.display = "none";
    }

    $("convertedInfo").textContent = `${fileName} — ${formatBytes(blob.size)} — ${state.conversionTimeMs}ms`;
    showSizeCompare(file.size, blob.size);

    ($("downloadBtn") as HTMLButtonElement).disabled = false;
    $("status").textContent = `Conversion complete in ${state.conversionTimeMs}ms`;
    $("status").className = "status success";
  } catch (err: unknown) {
    $("status").textContent = `Error: ${errorMessage(err)}`;
    $("status").className = "status error";
  } finally {
    state.isConverting = false;
    setBusy(false);
    convertBtn.textContent = "Convert";
  }
}

async function downloadAll(): Promise<void> {
  if (state.files.length === 0 || state.isConverting) return;

  const url = `${API_BASE}/local/convert/batch?${buildQuery()}`;
  const formData = new FormData();
  for (const file of state.files) formData.append("files", file);

  state.isConverting = true;
  setBusy(true, `Converting ${state.files.length} image${state.files.length === 1 ? "" : "s"}...`);

  try {
    const response = await fetch(url, { method: "POST", body: formData });
    if (!response.ok) {
      const err = await response.json();
      throw new Error(err.error || `HTTP ${response.status}`);
    }

    const blob = await response.blob();
    const fileName = fileNameFromDisposition(response.headers.get("content-disposition")) ?? "converted.zip";
    const objectUrl = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = objectUrl;
    a.download = fileName;
    a.click();
    URL.revokeObjectURL(objectUrl);

    $("status").textContent =
      `Downloaded ${fileName} (${formatBytes(blob.size)}). If a file failed, errors.txt inside the zip lists it.`;
    $("status").className = "status success";
  } catch (err: unknown) {
    $("status").textContent = `Error: ${errorMessage(err)}`;
    $("status").className = "status error";
  } finally {
    state.isConverting = false;
    setBusy(false);
  }
}

function setBusy(busy: boolean, status?: string): void {
  ($("convertBtn") as HTMLButtonElement).disabled = busy || activeFile() === null;
  ($("downloadAllBtn") as HTMLButtonElement).disabled = busy || state.files.length === 0;
  if (status) {
    $("status").textContent = status;
    $("status").className = "status info";
  }
}

function fileNameFromDisposition(header: string | null): string | null {
  if (!header) return null;
  const star = header.match(/filename\*=UTF-8''([^;]+)/i);
  if (star) return decodeURIComponent(star[1]);
  const match = header.match(/filename=([^;]+)/i);
  if (!match) return null;
  return match[1].trim().replace(/^["']|["']$/g, "");
}

function errorMessage(err: unknown): string {
  return err instanceof Error ? err.message : "Conversion failed";
}

function showSizeCompare(originalBytes: number, outputBytes: number): void {
  const compare = $("sizeCompare");
  const percent = originalBytes > 0 ? ((outputBytes - originalBytes) / originalBytes) * 100 : 0;
  const rounded = (Math.round(percent * 10) / 10).toFixed(1);
  const sign = percent > 0 ? "+" : "";
  compare.textContent = `${formatBytes(originalBytes)} → ${formatBytes(outputBytes)} (${sign}${rounded}%)`;
  compare.classList.toggle("smaller", percent < 0);
  compare.classList.toggle("larger", percent > 0);
  compare.hidden = false;
}

function hideSizeCompare(): void {
  const compare = $("sizeCompare");
  compare.hidden = true;
  compare.textContent = "";
  compare.classList.remove("smaller", "larger");
}

function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

function download(): void {
  if (!state.convertedBlobUrl || !state.convertedFileName) return;
  const a = document.createElement("a");
  a.href = state.convertedBlobUrl;
  a.download = state.convertedFileName;
  a.click();
}

function clear(): void {
  if (state.originalPreviewUrl) URL.revokeObjectURL(state.originalPreviewUrl);
  if (state.convertedBlobUrl) URL.revokeObjectURL(state.convertedBlobUrl);

  state.files = [];
  state.activeIndex = 0;
  state.originalPreviewUrl = null;
  state.convertedBlobUrl = null;
  state.convertedFileName = null;
  state.conversionTimeMs = null;

  ($("originalImage") as HTMLImageElement).style.display = "none";
  $("originalPlaceholder").style.display = "flex";
  $("originalInfo").textContent = "No file selected";

  ($("convertedImage") as HTMLImageElement).style.display = "none";
  $("convertedPlaceholder").style.display = "flex";
  ($("convertedPlaceholder") as HTMLElement).innerHTML =
    `<span class="placeholder-icon">🖼️</span><span>Converted image will appear here</span>`;
  $("convertedInfo").textContent = "Waiting for conversion...";
  hideSizeCompare();
  renderFileList();

  ($("convertBtn") as HTMLButtonElement).disabled = true;
  ($("downloadBtn") as HTMLButtonElement).disabled = true;
  ($("downloadAllBtn") as HTMLButtonElement).disabled = true;
  ($("fileInput") as HTMLInputElement).value = "";

  $("status").textContent = "Upload an image to get started";
  $("status").className = "status info";
}

document.addEventListener("DOMContentLoaded", init);
