import { HttpContextToken, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Observable, catchError, from, retry, switchMap, throwError, timer } from 'rxjs';
import { ToastService } from '../notifications/toast.service';
import { errorMessage } from './error-messages';

/** Set to true on a request whose errors the caller shows itself. */
export const SILENT_ERRORS = new HttpContextToken<boolean>(() => false);

/**
 * 503 means another module is still catching up (eventual consistency): retry a few times.
 * Other errors are shown as a toast with a localized message.
 */
export const apiErrorInterceptor: HttpInterceptorFn = (request, next) => {
  const toasts = inject(ToastService);

  return next(request).pipe(
    retry({
      count: 5,
      delay: (error) =>
        error instanceof HttpErrorResponse && error.status === 503 ? timer(700) : throwError(() => error),
    }),
    catchError(withReadableBody),
    catchError((error) => {
      if (!request.context.get(SILENT_ERRORS) && request.url.startsWith('/api')) {
        toasts.error(errorMessage(error));
      }

      return throwError(() => error);
    }),
  );
};

/** A failed download brings its problem details as a Blob: reads them, so the error code can be translated. */
function withReadableBody(error: unknown): Observable<never> {
  if (!(error instanceof HttpErrorResponse && error.error instanceof Blob)) return throwError(() => error);

  return from(error.error.text().then(parseJson)).pipe(
    switchMap((body) =>
      throwError(
        () =>
          new HttpErrorResponse({
            error: body,
            headers: error.headers,
            status: error.status,
            statusText: error.statusText,
            url: error.url ?? undefined,
          }),
      ),
    ),
  );
}

function parseJson(text: string): unknown {
  try {
    return JSON.parse(text);
  } catch {
    return null;
  }
}
