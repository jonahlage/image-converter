// GitHub Pages calls the Railway API. Localhost keeps the development API.
// A hosting page can still override the base with window.__API_BASE__.
const API_BASE = resolveApiBase();

function resolveApiBase(): string {
  const override = (window as Window & { __API_BASE__?: string }).__API_BASE__;
  if (typeof override === "string" && override.length > 0) return override;
  if (location.hostname.endsWith("github.io")) {
    return "https://imageconverter.up.railway.app/image-converter";
  }
  return "http://localhost:5000/image-converter";
}

interface CropRect {
  x: number;
  y: number;
  width: number;
  height: number;
}

interface ConversionState {
  files: File[];
  activeIndex: number;
  originalPreviewUrl: string | null;
  convertedBlobUrl: string | null;
  convertedFileName: string | null;
  isConverting: boolean;
  conversionTimeMs: number | null;
  rotate: 0 | 90 | 180 | 270;
  flipHorizontal: boolean;
  flipVertical: boolean;
  crop: CropRect | null;
  sourceImage: HTMLImageElement | null;
  previewScale: number;
  orientedWidth: number;
  orientedHeight: number;
}

const state: ConversionState = {
  files: [],
  activeIndex: 0,
  originalPreviewUrl: null,
  convertedBlobUrl: null,
  convertedFileName: null,
  isConverting: false,
  conversionTimeMs: null,
  rotate: 0,
  flipHorizontal: false,
  flipVertical: false,
  crop: null,
  sourceImage: null,
  previewScale: 1,
  orientedWidth: 0,
  orientedHeight: 0,
};

let dragStart: { x: number; y: number } | null = null;

const IMAGE_ICON = `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="5" width="18" height="14" rx="2"/><circle cx="8.5" cy="10" r="1.4"/><path d="M21 16.2 16.2 11.5 7 20"/></svg>`;
const IMAGE_OFF_ICON = `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="5" width="18" height="14" rx="2"/><path d="M4 4l16 16"/><circle cx="8.5" cy="10" r="1.4"/><path d="M21 16.2 16.2 11.5 10.4 17.2"/></svg>`;

function $(id: string): HTMLElement {
  return document.getElementById(id)!;
}

function setLaidOutVisible(el: HTMLElement, visible: boolean): void {
  el.classList.toggle("is-concealed", !visible);
  el.setAttribute("aria-hidden", visible ? "false" : "true");
}

function setStatus(text: string, kind: "idle" | "info" | "success" | "error" = "idle"): void {
  const status = $("status");
  status.textContent = text;
  status.className = kind === "idle" || !text ? "status" : `status ${kind}`;
  if (kind === "error") {
    status.setAttribute("role", "alert");
    status.removeAttribute("aria-live");
  } else {
    status.setAttribute("role", "status");
    status.setAttribute("aria-live", "polite");
  }
}

function setPlaceholder(id: string, icon: string, text: string): void {
  const placeholder = $(id);
  placeholder.style.display = "flex";
  placeholder.innerHTML = `<span class="placeholder-icon" aria-hidden="true">${icon}</span><span>${text}</span>`;
}

function setConvertingUi(converting: boolean): void {
  $("convertedCard").classList.toggle("is-converting", converting);
  $("convertedCard").setAttribute("aria-busy", converting ? "true" : "false");
}

function activeFile(): File | null {
  return state.files[state.activeIndex] ?? null;
}

function filesFromClipboard(data: DataTransfer | null): File[] {
  if (!data) return [];
  const files: File[] = [];
  if (data.items) {
    for (const item of data.items) {
      if (item.kind !== "file") continue;
      const file = item.getAsFile();
      if (file) files.push(namePastedFile(file, files.length + 1));
    }
  }
  if (files.length === 0) {
    for (const file of data.files) files.push(namePastedFile(file, files.length + 1));
  }
  return files;
}

function namePastedFile(file: File, index: number): File {
  if (file.name && file.name !== "image.png" && file.name !== "blob") return file;
  const subtype = (file.type || "image/png").split("/")[1] || "png";
  const extension = subtype === "jpeg" ? "jpg" : subtype;
  const name = index === 1 ? `pasted-image.${extension}` : `pasted-image-${index}.${extension}`;
  return new File([file], name, { type: file.type || "image/png" });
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

  window.addEventListener("dragover", (event: DragEvent) => {
    if (!event.dataTransfer) return;
    event.preventDefault();
    dropzone.classList.add("dragover");
  });
  window.addEventListener("dragleave", (event: DragEvent) => {
    if (event.relatedTarget) return;
    dropzone.classList.remove("dragover");
  });
  window.addEventListener("drop", (event: DragEvent) => {
    dropzone.classList.remove("dragover");
    if (event.target instanceof Node && dropzone.contains(event.target)) return;
    event.preventDefault();
    const files = event.dataTransfer?.files;
    if (files?.length) addFiles(Array.from(files));
  });
  window.addEventListener("paste", (event: ClipboardEvent) => {
    const target = event.target;
    if (target instanceof HTMLInputElement || target instanceof HTMLTextAreaElement) return;
    const files = filesFromClipboard(event.clipboardData);
    if (files.length === 0) return;
    event.preventDefault();
    addFiles(files);
  });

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

  $("rotateBtn").addEventListener("click", () => {
    state.rotate = ((state.rotate + 90) % 360) as 0 | 90 | 180 | 270;
    state.crop = null;
    syncTransformControls();
    renderOriginal();
  });
  $("flipHorizontalBtn").addEventListener("click", () => {
    state.flipHorizontal = !state.flipHorizontal;
    state.crop = null;
    syncTransformControls();
    renderOriginal();
  });
  $("flipVerticalBtn").addEventListener("click", () => {
    state.flipVertical = !state.flipVertical;
    state.crop = null;
    syncTransformControls();
    renderOriginal();
  });
  $("clearCropBtn").addEventListener("click", () => {
    state.crop = null;
    renderOriginal();
    updateCropInfo();
  });

  window.addEventListener("resize", () => {
    if (state.sourceImage) renderOriginal();
  });

  const canvas = $("originalCanvas") as HTMLCanvasElement;
  canvas.addEventListener("pointerdown", (event: PointerEvent) => {
    if (!state.sourceImage) return;
    canvas.setPointerCapture(event.pointerId);
    dragStart = canvasPoint(canvas, event);
  });
  canvas.addEventListener("pointermove", (event: PointerEvent) => {
    if (!dragStart) return;
    state.crop = cropFromDrag(dragStart, canvasPoint(canvas, event));
    renderOriginal();
    updateCropInfo();
  });
  const finishDrag = (event: PointerEvent) => {
    if (!dragStart) return;
    state.crop = cropFromDrag(dragStart, canvasPoint(canvas, event));
    dragStart = null;
    renderOriginal();
    updateCropInfo();
  };
  canvas.addEventListener("pointerup", finishDrag);
  canvas.addEventListener("pointercancel", () => {
    dragStart = null;
  });
  syncTransformControls();
}

function usesQuality(format: string): boolean {
  return format === "1" || format === "2" || format === "8";
}

function usesLossless(format: string): boolean {
  return format === "2" || format === "8";
}

function syncQualityControls(): void {
  const format = ($("formatSelect") as HTMLSelectElement).value;
  const lossless = ($("losslessInput") as HTMLInputElement).checked && usesLossless(format);
  const showQuality = usesQuality(format) && !lossless;
  const showLossless = usesLossless(format);
  setLaidOutVisible($("qualityGroup"), showQuality);
  setLaidOutVisible($("losslessGroup"), showLossless);
  ($("qualityInput") as HTMLInputElement).disabled = !showQuality;
  ($("losslessInput") as HTMLInputElement).disabled = !showLossless;
  $("qualityValue").textContent = ($("qualityInput") as HTMLInputElement).value;
}

function buildQuery(): string {
  const outputFormat = ($("formatSelect") as HTMLSelectElement).value;
  const params = new URLSearchParams();
  if (outputFormat === "favicon") {
    params.set("outputFormat", "0");
    params.set("favicon", "true");
  } else {
    params.set("outputFormat", outputFormat);
  }
  if (usesQuality(outputFormat)) {
    const lossless = ($("losslessInput") as HTMLInputElement).checked && usesLossless(outputFormat);
    if (lossless) params.set("lossless", "true");
    else params.set("quality", ($("qualityInput") as HTMLInputElement).value || "85");
  }
  const resizeWidth = ($("widthInput") as HTMLInputElement).value;
  const resizeHeight = ($("heightInput") as HTMLInputElement).value;
  params.set(
    "stripMetadata",
    ($("stripMetadataInput") as HTMLInputElement).checked ? "true" : "false");
  if (state.rotate) params.set("rotate", String(state.rotate));
  if (state.flipHorizontal) params.set("flipHorizontal", "true");
  if (state.flipVertical) params.set("flipVertical", "true");
  if (state.crop) {
    params.set("cropX", String(state.crop.x));
    params.set("cropY", String(state.crop.y));
    params.set("cropWidth", String(state.crop.width));
    params.set("cropHeight", String(state.crop.height));
  }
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
  setStatus(count === 1 ? `Loaded "${state.files[0].name}"` : `${count} images loaded`, "info");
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
  const showDownloadAll = state.files.length >= 2;
  setLaidOutVisible(downloadAllBtn, showDownloadAll);
  downloadAllBtn.disabled = !showDownloadAll || state.isConverting;
  if (state.files.length === 0) {
    return;
  }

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

  const previewUrl = URL.createObjectURL(file);
  state.originalPreviewUrl = previewUrl;
  state.convertedBlobUrl = null;
  state.convertedFileName = null;
  state.conversionTimeMs = null;
  state.crop = null;
  state.sourceImage = null;
  ($("originalCanvas") as HTMLCanvasElement).hidden = true;
  ($("originalImage") as HTMLImageElement).style.display = "none";
  updateCropInfo();

  const ext = file.name.split(".").pop()?.toUpperCase() || "?";
  $("originalInfo").textContent = `${file.name} — ${ext} — ${formatBytes(file.size)}`;

  const image = new Image();
  image.onload = () => {
    if (state.originalPreviewUrl !== previewUrl) return;
    state.sourceImage = image;
    $("originalPlaceholder").style.display = "none";
    renderOriginal();
    $("originalInfo").textContent =
      `${file.name} — ${image.naturalWidth}×${image.naturalHeight} — ${formatBytes(file.size)}`;
  };
  image.onerror = () => {
    if (state.originalPreviewUrl !== previewUrl) return;
    state.sourceImage = null;
    ($("originalCanvas") as HTMLCanvasElement).hidden = true;
    if (isHeifFile(file)) {
      setPlaceholder(
        "originalPlaceholder",
        IMAGE_OFF_ICON,
        "This browser cannot preview HEIC/HEIF. Convert the image to see the result.");
    } else {
      setPlaceholder("originalPlaceholder", IMAGE_ICON, "No image");
    }
  };
  image.src = previewUrl;

  ($("convertedImage") as HTMLImageElement).style.display = "none";
  setPlaceholder("convertedPlaceholder", IMAGE_ICON, "Not converted yet");
  $("convertedInfo").textContent = "Not converted yet";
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
  setConvertingUi(true);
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
      throw new Error(await readError(response));
    }

    const blob = await response.blob();
    const fileName = fileNameFromDisposition(response.headers.get("content-disposition")) ?? "converted";

    if (state.convertedBlobUrl) URL.revokeObjectURL(state.convertedBlobUrl);

    state.convertedBlobUrl = URL.createObjectURL(blob);
    state.convertedFileName = fileName;

    const convImg = $("convertedImage") as HTMLImageElement;

    const nonPreviewFormats = ["3", "4", "6", "7", "favicon"]; // Bmp, Tiff, Tga, Qoi, favicon zip
    const showDownloadFallback = () => {
      convImg.style.display = "none";
      setPlaceholder("convertedPlaceholder", IMAGE_OFF_ICON, "No preview for this format");
    };
    if (nonPreviewFormats.includes(outputFormat)) {
      showDownloadFallback();
    } else {
      convImg.onerror = () => showDownloadFallback();
      convImg.src = state.convertedBlobUrl;
      convImg.style.display = "block";
      $("convertedPlaceholder").style.display = "none";
    }

    const dimensions = outputDimensions(response);
    const dimensionText = dimensions ? `${dimensions} — ` : "";
    $("convertedInfo").textContent =
      `${fileName} — ${dimensionText}${formatBytes(blob.size)} — ${state.conversionTimeMs}ms`;
    showSizeCompare(file.size, blob.size);

    ($("downloadBtn") as HTMLButtonElement).disabled = false;
    setStatus(`Conversion complete in ${state.conversionTimeMs}ms`, "success");
  } catch (err: unknown) {
    setStatus(`Error: ${errorMessage(err)}`, "error");
  } finally {
    state.isConverting = false;
    setConvertingUi(false);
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
  setConvertingUi(true);

  try {
    const response = await fetch(url, { method: "POST", body: formData });
    if (!response.ok) {
      throw new Error(await readError(response));
    }

    const blob = await response.blob();
    const fileName = fileNameFromDisposition(response.headers.get("content-disposition")) ?? "converted.zip";
    const objectUrl = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = objectUrl;
    a.download = fileName;
    a.click();
    URL.revokeObjectURL(objectUrl);

    setStatus(`Downloaded ${fileName} (${formatBytes(blob.size)})`, "success");
  } catch (err: unknown) {
    setStatus(`Error: ${errorMessage(err)}`, "error");
  } finally {
    state.isConverting = false;
    setConvertingUi(false);
    setBusy(false);
  }
}

function setBusy(busy: boolean, status?: string): void {
  ($("convertBtn") as HTMLButtonElement).disabled = busy || activeFile() === null;
  const downloadAllBtn = $("downloadAllBtn") as HTMLButtonElement;
  downloadAllBtn.disabled = busy || state.files.length < 2;
  if (status) {
    setStatus(status, "info");
  }
}

function outputDimensions(response: Response): string {
  const width = response.headers.get("x-output-width");
  const height = response.headers.get("x-output-height");
  if (!width || !height) return "";
  return `${width}×${height}`;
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

function isHeifFile(file: File): boolean {
  const name = file.name.toLowerCase();
  const type = (file.type || "").toLowerCase();
  return name.endsWith(".heic")
    || name.endsWith(".heif")
    || type === "image/heic"
    || type === "image/heif"
    || type === "image/heic-sequence"
    || type === "image/heif-sequence";
}

async function readError(response: Response): Promise<string> {
  let message = `HTTP ${response.status}`;
  try {
    const err = await response.json() as { error?: string };
    if (err.error) message = err.error;
  } catch {
    // Keep the status text when the body is not JSON.
  }

  if (response.status !== 429) return message;

  const retry = response.headers.get("retry-after");
  if (retry && !message.toLowerCase().includes("retry")) {
    return `${message} Retry after ${retry} seconds.`;
  }
  return message || "Too many requests. Try again later.";
}

function showSizeCompare(originalBytes: number, outputBytes: number): void {
  const compare = $("sizeCompare");
  const percent = originalBytes > 0 ? ((outputBytes - originalBytes) / originalBytes) * 100 : 0;
  const rounded = (Math.round(percent * 10) / 10).toFixed(1);
  const sign = percent > 0 ? "+" : "";
  compare.textContent = `${formatBytes(originalBytes)} → ${formatBytes(outputBytes)} (${sign}${rounded}%)`;
  compare.classList.toggle("smaller", percent < 0);
  compare.classList.toggle("larger", percent > 0);
  setLaidOutVisible(compare, true);
}

function hideSizeCompare(): void {
  const compare = $("sizeCompare");
  setLaidOutVisible(compare, false);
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
  state.rotate = 0;
  state.flipHorizontal = false;
  state.flipVertical = false;
  state.crop = null;
  state.sourceImage = null;
  dragStart = null;
  syncTransformControls();
  updateCropInfo();
  ($("originalCanvas") as HTMLCanvasElement).hidden = true;

  ($("originalImage") as HTMLImageElement).style.display = "none";
  setPlaceholder("originalPlaceholder", IMAGE_ICON, "No image");
  $("originalInfo").textContent = "No image";

  ($("convertedImage") as HTMLImageElement).style.display = "none";
  setPlaceholder("convertedPlaceholder", IMAGE_ICON, "Not converted yet");
  $("convertedInfo").textContent = "Not converted yet";
  hideSizeCompare();
  setConvertingUi(false);
  renderFileList();

  ($("convertBtn") as HTMLButtonElement).disabled = true;
  ($("downloadBtn") as HTMLButtonElement).disabled = true;
  ($("downloadAllBtn") as HTMLButtonElement).disabled = true;
  ($("fileInput") as HTMLInputElement).value = "";

  setStatus("", "idle");
}

function syncTransformControls(): void {
  $("rotateBtn").textContent = `Rotation: ${state.rotate}°`;
  $("flipHorizontalBtn").setAttribute("aria-pressed", state.flipHorizontal ? "true" : "false");
  $("flipVerticalBtn").setAttribute("aria-pressed", state.flipVertical ? "true" : "false");
  updateCropInfo();
}

function updateCropInfo(): void {
  const info = $("cropInfo");
  if (!state.crop) {
    info.textContent = "";
    setLaidOutVisible(info, false);
    return;
  }
  info.textContent = `${state.crop.width}×${state.crop.height} · ${state.crop.x}, ${state.crop.y}`;
  setLaidOutVisible(info, true);
}

function renderOriginal(): void {
  const canvas = $("originalCanvas") as HTMLCanvasElement;
  const image = state.sourceImage;
  if (!image) {
    canvas.hidden = true;
    return;
  }

  const srcW = image.naturalWidth;
  const srcH = image.naturalHeight;
  const swapped = state.rotate === 90 || state.rotate === 270;
  const destW = swapped ? srcH : srcW;
  const destH = swapped ? srcW : srcH;
  state.orientedWidth = destW;
  state.orientedHeight = destH;
  const body = canvas.parentElement;
  const maxW = Math.max(1, (body?.clientWidth ?? 460) - 32);
  const maxH = Math.max(1, (body?.clientHeight ?? 380) - 32);
  const scale = Math.min(maxW / destW, maxH / destH, 1);
  state.previewScale = scale;
  canvas.width = Math.max(1, Math.round(destW * scale));
  canvas.height = Math.max(1, Math.round(destH * scale));
  canvas.hidden = false;

  const ctx = canvas.getContext("2d");
  if (!ctx) return;
  ctx.clearRect(0, 0, canvas.width, canvas.height);
  ctx.save();
  ctx.translate(canvas.width / 2, canvas.height / 2);
  ctx.scale(state.flipHorizontal ? -1 : 1, state.flipVertical ? -1 : 1);
  ctx.rotate((state.rotate * Math.PI) / 180);
  ctx.drawImage(image, -(srcW * scale) / 2, -(srcH * scale) / 2, srcW * scale, srcH * scale);
  ctx.restore();

  if (!state.crop) return;
  const x = state.crop.x * scale;
  const y = state.crop.y * scale;
  const w = state.crop.width * scale;
  const h = state.crop.height * scale;
  ctx.fillStyle = "rgba(0, 0, 0, 0.45)";
  ctx.fillRect(0, 0, canvas.width, y);
  ctx.fillRect(0, y, x, h);
  ctx.fillRect(x + w, y, Math.max(0, canvas.width - x - w), h);
  ctx.fillRect(0, y + h, canvas.width, Math.max(0, canvas.height - y - h));
  ctx.strokeStyle = "#a5b4fc";
  ctx.lineWidth = 2;
  ctx.strokeRect(x + 1, y + 1, Math.max(0, w - 2), Math.max(0, h - 2));
}

function canvasPoint(canvas: HTMLCanvasElement, event: PointerEvent): { x: number; y: number } {
  const rect = canvas.getBoundingClientRect();
  const scaleX = rect.width > 0 ? canvas.width / rect.width : 1;
  const scaleY = rect.height > 0 ? canvas.height / rect.height : 1;
  return {
    x: (event.clientX - rect.left) * scaleX,
    y: (event.clientY - rect.top) * scaleY,
  };
}

function cropFromDrag(
  start: { x: number; y: number },
  end: { x: number; y: number }): CropRect | null {
  const scale = state.previewScale || 1;
  const x0 = clamp(Math.round(Math.min(start.x, end.x) / scale), 0, state.orientedWidth);
  const y0 = clamp(Math.round(Math.min(start.y, end.y) / scale), 0, state.orientedHeight);
  const x1 = clamp(Math.round(Math.max(start.x, end.x) / scale), 0, state.orientedWidth);
  const y1 = clamp(Math.round(Math.max(start.y, end.y) / scale), 0, state.orientedHeight);
  const width = x1 - x0;
  const height = y1 - y0;
  if (width < 1 || height < 1) return null;
  return { x: x0, y: y0, width, height };
}

function clamp(value: number, min: number, max: number): number {
  return Math.min(max, Math.max(min, value));
}

document.addEventListener("DOMContentLoaded", init);
