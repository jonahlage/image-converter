// API_BASE: reads from a global set by the hosting page, or falls back to localhost for development
const API_BASE = (window as any).__API_BASE__ || "http://localhost:5000/image-converter";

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

function $(id: string): HTMLElement {
  return document.getElementById(id)!;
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
  $("qualityGroup").hidden = !usesQuality(format) || lossless;
  $("losslessGroup").hidden = !usesLossless(format);
  ($("qualityInput") as HTMLInputElement).disabled = lossless;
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
    $("originalPlaceholder").style.display = "flex";
  };
  image.src = previewUrl;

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

    const nonPreviewFormats = ["3", "4", "6", "7", "favicon"]; // Bmp, Tiff, Tga, Qoi, favicon zip
    const showDownloadFallback = () => {
      convImg.style.display = "none";
      $("convertedPlaceholder").style.display = "flex";
      ($("convertedPlaceholder") as HTMLElement).innerHTML =
        `<span class="placeholder-icon">✅</span><span>Converted to ${fileName}</span><span style="font-size:0.85rem;opacity:0.6;">Browser can't preview this format — use Download</span>`;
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

function syncTransformControls(): void {
  $("rotateBtn").textContent = `Rotation: ${state.rotate}°`;
  $("flipHorizontalBtn").setAttribute("aria-pressed", state.flipHorizontal ? "true" : "false");
  $("flipVerticalBtn").setAttribute("aria-pressed", state.flipVertical ? "true" : "false");
  updateCropInfo();
}

function updateCropInfo(): void {
  const info = $("cropInfo");
  info.textContent = state.crop
    ? `Crop ${state.crop.x}, ${state.crop.y} · ${state.crop.width}×${state.crop.height}`
    : "Drag on the original preview to crop";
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
  const scale = Math.min(460 / destW, 350 / destH, 1);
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
