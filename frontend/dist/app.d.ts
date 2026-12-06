declare const API_BASE: any;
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
declare const state: ConversionState;
declare let dragStart: {
    x: number;
    y: number;
} | null;
declare function $(id: string): HTMLElement;
declare function activeFile(): File | null;
declare function filesFromClipboard(data: DataTransfer | null): File[];
declare function namePastedFile(file: File, index: number): File;
declare function init(): void;
declare function usesQuality(format: string): boolean;
declare function usesLossless(format: string): boolean;
declare function syncQualityControls(): void;
declare function buildQuery(): string;
declare function addFiles(incoming: File[]): void;
declare function selectFile(index: number): void;
declare function removeFile(index: number): void;
declare function renderFileList(): void;
declare function showActiveFile(): void;
declare function convert(): Promise<void>;
declare function downloadAll(): Promise<void>;
declare function setBusy(busy: boolean, status?: string): void;
declare function outputDimensions(response: Response): string;
declare function fileNameFromDisposition(header: string | null): string | null;
declare function errorMessage(err: unknown): string;
declare function showSizeCompare(originalBytes: number, outputBytes: number): void;
declare function hideSizeCompare(): void;
declare function formatBytes(bytes: number): string;
declare function download(): void;
declare function clear(): void;
declare function syncTransformControls(): void;
declare function updateCropInfo(): void;
declare function renderOriginal(): void;
declare function canvasPoint(canvas: HTMLCanvasElement, event: PointerEvent): {
    x: number;
    y: number;
};
declare function cropFromDrag(start: {
    x: number;
    y: number;
}, end: {
    x: number;
    y: number;
}): CropRect | null;
declare function clamp(value: number, min: number, max: number): number;
