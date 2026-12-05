declare const API_BASE: any;
interface ConversionState {
    originalFile: File | null;
    originalPreviewUrl: string | null;
    convertedBlobUrl: string | null;
    convertedFileName: string | null;
    isConverting: boolean;
    conversionTimeMs: number | null;
}
declare const state: ConversionState;
declare function $(id: string): HTMLElement;
declare function init(): void;
declare function usesQuality(format: string): boolean;
declare function syncQualityControls(): void;
declare function handleFile(file: File): void;
declare function convert(): Promise<void>;
declare function showSizeCompare(originalBytes: number, outputBytes: number): void;
declare function hideSizeCompare(): void;
declare function formatBytes(bytes: number): string;
declare function download(): void;
declare function clear(): void;
