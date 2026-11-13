// FR-004 account-deletion UI helpers. These only shape status for the signed-in
// user; they never send a user id and never trigger permanent deletion.

function canCancelDeletionRequest(status) {
  // Match DeletionPolicy.CanCancel: only Pending / Unreviewed.
  return status === 'Pending' || status === 'Unreviewed';
}

function toDeletionRequestView(response) {
  if (!response) return null;
  return {
    deletionRequestId: response.deletionRequestId ?? response.DeletionRequestId ?? null,
    requestedAt: response.requestedAt ?? response.RequestedAt ?? null,
    status: response.status ?? response.Status ?? null,
    scheduledDeletionAt:
      response.scheduledDeletionAt ?? response.ScheduledDeletionAt ?? null,
    cancelledAt: response.cancelledAt ?? response.CancelledAt ?? null,
  };
}

function formatDeletionWhen(value) {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '';
  return date.toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' });
}

function describePendingDeletion(request) {
  if (!request) return null;
  const status = request.status || 'Pending';
  const scheduled = request.scheduledDeletionAt
    ? formatDeletionWhen(request.scheduledDeletionAt)
    : '';

  if (status === 'Pending' && scheduled) {
    return {
      kind: 'warning',
      title: `Deletion request pending. Your account and personal data have not been deleted yet. Your account stays active until ${scheduled}.`,
    };
  }

  if (status === 'Unreviewed') {
    return {
      kind: 'warning',
      title:
        'Deletion request received and awaiting review. Your account and personal data have not been deleted yet.',
    };
  }

  if (status === 'Processing') {
    return {
      kind: 'warning',
      title:
        'Deletion is processing. This request can no longer be cancelled from the app. Your account data is being cleaned up according to the retention policy.',
    };
  }

  if (status === 'Failed') {
    return {
      kind: 'danger',
      title:
        'Deletion processing failed and will be retried by the server. The request cannot be cancelled from the app.',
    };
  }

  if (status === 'Completed') {
    return {
      kind: 'warning',
      title: 'Deletion processing has completed for this request.',
    };
  }

  return {
    kind: 'warning',
    title:
      'Deletion request pending. Your account and personal data have not been deleted yet.',
  };
}

module.exports = {
  canCancelDeletionRequest,
  toDeletionRequestView,
  formatDeletionWhen,
  describePendingDeletion,
};
