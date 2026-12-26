/** Time for the browser to start the download before the data is released. */
const RELEASE_DELAY_MS = 60_000;

/** Saves data as a file, like a link with `download` would. */
export function saveFile(content: Blob, fileName: string): void {
  const url = URL.createObjectURL(content);
  const link = document.createElement('a');

  link.href = url;
  link.download = fileName;
  document.body.append(link);
  link.click();
  link.remove();

  setTimeout(() => URL.revokeObjectURL(url), RELEASE_DELAY_MS);
}
