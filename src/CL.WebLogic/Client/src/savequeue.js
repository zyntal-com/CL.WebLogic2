/**
 * The order of instant saves for one control (no DOM). At most one request is in flight; while it is, only the newest
 * value waits, so answers cannot arrive out of order and a slider does not send every step.
 *
 * - success: the sent value (or the one the server answered with) is the confirmed one;
 * - failure with a newer value waiting: that value is sent, the control is left alone;
 * - failure otherwise: the control goes back to the confirmed value.
 *
 * `apply` also gets the value that was sent and the error, so the caller can leave a control alone that moved on meanwhile.
 *
 * @param {{ confirmed: any, send: (value: any) => Promise<{ value?: any } | void>, apply: (value: any, detail: { sent: any, error: any }) => void,
 *           state: (name: 'saving' | 'saved' | 'failed', detail: { value: any, confirmed: any, error?: any }) => void }} options
 */
export function createSaveQueue({ confirmed, send, apply, state }) {
  let active = false;
  let result = null;
  let waiting = null;
  let current;

  async function run(value) {
    current = value;
    let error;
    for (;;) {
      waiting = null;
      error = null;
      state('saving', { value: current, confirmed });
      try {
        const answer = await send(current);
        confirmed = answer && answer.value !== undefined ? answer.value : current;
      } catch (reason) {
        error = reason || new Error('The save failed.');
      }
      if (!waiting || (!error && Object.is(waiting.value, confirmed))) break;
      current = waiting.value;
    }
    // Over before anyone is told: a save started from the callbacks below is a new one, not one that waits for this.
    waiting = null;
    active = false;
    const sent = current;
    const kept = confirmed;
    if (error || !Object.is(kept, sent)) apply(kept, { sent, error });
    state(error ? 'failed' : 'saved', { value: sent, confirmed: kept, error });
    return !error;
  }

  return {
    /** Saves value; resolves true when the last value was saved. */
    save(value) {
      if (active) {
        waiting = { value };
        return result;
      }
      active = true;
      let settle;
      result = new Promise((resolve, reject) => { settle = { resolve, reject }; });
      const mine = result; // run() may already start the next save before it returns
      run(value).then(settle.resolve, settle.reject);
      return mine;
    },
    get busy() {
      return active;
    },
    get confirmed() {
      return confirmed;
    },
    /** What the control should show: the newest value on its way, or else the confirmed one. */
    get latest() {
      return waiting ? waiting.value : active ? current : confirmed;
    }
  };
}
