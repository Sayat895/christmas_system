import {
  escapeHtml,
  formatDateKeyRu,
  formatUtcDateKey,
  parseDateKeyUtc,
  todayDateKey
} from './ui.js';

const MS_PER_DAY = 86_400_000;
const CALENDAR_CELL_COUNT = 42;

const monthYearFormatter = new Intl.DateTimeFormat('ru-RU', {
  month: 'long',
  year: 'numeric',
  timeZone: 'UTC'
});

let activePicker = null;

export function renderDatePickerField(fieldName, selectedDateKey = '', minDateKey = '') {
  const initialMonth = (selectedDateKey || minDateKey || todayDateKey()).slice(0, 7);
  const label = selectedDateKey ? escapeHtml(formatDateKeyRu(selectedDateKey)) : 'Выберите дату';

  return `<div class="date-picker" data-date-picker data-calendar-month="${escapeHtml(initialMonth)}" data-min-date="${escapeHtml(minDateKey)}">
    <input type="hidden" name="${escapeHtml(fieldName)}" value="${escapeHtml(selectedDateKey)}" data-date-value>
    <button class="date-picker-trigger" type="button" data-date-trigger aria-haspopup="dialog" aria-expanded="false" aria-invalid="false">
      <span data-date-label>${label}</span>
      <svg class="date-picker-icon" viewBox="0 0 20 20" fill="none" aria-hidden="true">
        <rect x="3" y="4.5" width="14" height="12.5" rx="2" stroke="currentColor" stroke-width="1.5"/>
        <path d="M6.5 2.75v3.5M13.5 2.75v3.5M3.5 8h13" stroke="currentColor" stroke-width="1.5" stroke-linecap="round"/>
        <path d="M6.5 11.5h.01M10 11.5h.01M13.5 11.5h.01M6.5 14.5h.01M10 14.5h.01" stroke="currentColor" stroke-width="2" stroke-linecap="round"/>
      </svg>
    </button>
    <div class="calendar-popover" data-date-popover role="dialog" aria-label="Выбор даты" hidden>
      <div class="calendar-heading">
        <button class="calendar-nav-button" type="button" data-calendar-prev aria-label="Предыдущий месяц">‹</button>
        <strong data-calendar-month-label></strong>
        <button class="calendar-nav-button" type="button" data-calendar-next aria-label="Следующий месяц">›</button>
      </div>
      <div class="calendar-weekdays" aria-hidden="true">
        <span>Пн</span><span>Вт</span><span>Ср</span><span>Чт</span><span>Пт</span><span>Сб</span><span>Вс</span>
      </div>
      <div class="calendar-days" data-calendar-days></div>
      <p class="date-picker-error" data-date-error hidden>Выберите дату.</p>
    </div>
  </div>`;
}

export function closeActiveDatePicker(restoreFocus = false) {
  if (!activePicker) return;

  const picker = activePicker;
  picker.querySelector('[data-date-popover]').hidden = true;
  picker.querySelector('[data-date-trigger]').setAttribute('aria-expanded', 'false');
  activePicker = null;

  if (restoreFocus) {
    picker.querySelector('[data-date-trigger]')?.focus();
  }
}

export function validateFormDatePickers(form) {
  const missingPicker = [...form.querySelectorAll('[data-date-picker]')]
    .find(picker => !picker.querySelector('[data-date-value]').value);
  if (!missingPicker) return true;

  closeActiveDatePicker();
  activePicker = missingPicker;
  renderCalendarGrid(missingPicker);

  const trigger = missingPicker.querySelector('[data-date-trigger]');
  missingPicker.querySelector('[data-date-popover]').hidden = false;
  missingPicker.querySelector('[data-date-error]').hidden = false;
  missingPicker.dataset.invalid = 'true';
  trigger.setAttribute('aria-expanded', 'true');
  trigger.setAttribute('aria-invalid', 'true');
  trigger.focus();
  return false;
}

function renderCalendarGrid(picker) {
  const [year, month] = picker.dataset.calendarMonth.split('-').map(Number);
  const firstOfMonth = new Date(Date.UTC(year, month - 1, 1));
  const mondayOffset = (firstOfMonth.getUTCDay() + 6) % 7;
  const gridStartMs = firstOfMonth.getTime() - mondayOffset * MS_PER_DAY;
  const selectedDateKey = picker.querySelector('[data-date-value]').value;
  const minDateKey = picker.dataset.minDate;

  picker.querySelector('[data-calendar-month-label]').textContent = monthYearFormatter.format(firstOfMonth);
  picker.querySelector('[data-calendar-days]').innerHTML = Array.from({ length: CALENDAR_CELL_COUNT }, (_, index) => {
    const cellDate = new Date(gridStartMs + index * MS_PER_DAY);
    const cellDateKey = formatUtcDateKey(cellDate);
    const isOutsideMonth = cellDate.getUTCMonth() !== month - 1;
    const isSelected = cellDateKey === selectedDateKey;
    const isDisabled = Boolean(minDateKey && cellDateKey < minDateKey);
    const classes = [
      'calendar-day',
      isOutsideMonth ? 'calendar-day-outside' : '',
      isSelected ? 'is-selected' : ''
    ].filter(Boolean).join(' ');

    return `<button class="${classes}" type="button" data-calendar-day="${cellDateKey}" aria-label="${formatDateKeyRu(cellDateKey)}" aria-pressed="${isSelected}" tabindex="${isSelected ? '0' : '-1'}" ${isDisabled ? 'disabled' : ''}>${cellDate.getUTCDate()}</button>`;
  }).join('');

  const focusableDay = picker.querySelector('.calendar-day.is-selected:not(:disabled)')
    || picker.querySelector('.calendar-day:not(:disabled)');
  if (focusableDay) focusableDay.tabIndex = 0;

  const monthKey = `${year}-${String(month).padStart(2, '0')}`;
  picker.querySelector('[data-calendar-prev]').disabled = Boolean(minDateKey && monthKey <= minDateKey.slice(0, 7));
}

function shiftPickerMonth(picker, monthDelta) {
  const [year, month] = picker.dataset.calendarMonth.split('-').map(Number);
  picker.dataset.calendarMonth = formatUtcDateKey(new Date(Date.UTC(year, month - 1 + monthDelta, 1))).slice(0, 7);
  renderCalendarGrid(picker);
}

export function setupDatePickerDelegation(rootElement) {
  rootElement.addEventListener('click', event => {
    const target = event.target instanceof Element ? event.target : null;
    const picker = target?.closest('[data-date-picker]');
    const trigger = target?.closest('[data-date-trigger]');

    if (trigger && picker) {
      if (activePicker === picker) {
        closeActiveDatePicker();
        return;
      }

      closeActiveDatePicker();
      activePicker = picker;
      if (!picker.dataset.calendarMonth) {
        picker.dataset.calendarMonth = (picker.querySelector('[data-date-value]').value || todayDateKey()).slice(0, 7);
      }
      renderCalendarGrid(picker);
      picker.querySelector('[data-date-popover]').hidden = false;
      trigger.setAttribute('aria-expanded', 'true');

      const preferredDay = picker.querySelector('.calendar-day.is-selected:not(:disabled)')
        || picker.querySelector('.calendar-day:not(:disabled)');
      preferredDay?.focus();
      return;
    }

    if (target?.closest('[data-calendar-prev]') && picker) {
      shiftPickerMonth(picker, -1);
      return;
    }

    if (target?.closest('[data-calendar-next]') && picker) {
      shiftPickerMonth(picker, 1);
      return;
    }

    const dayButton = target?.closest('[data-calendar-day]');
    if (dayButton && picker) {
      const chosenKey = dayButton.dataset.calendarDay;
      const formattedDate = formatDateKeyRu(chosenKey);
      const pickerTrigger = picker.querySelector('[data-date-trigger]');

      picker.querySelector('[data-date-value]').value = chosenKey;
      picker.querySelector('[data-date-label]').textContent = formattedDate;
      pickerTrigger.setAttribute('aria-label', `Выбранная дата: ${formattedDate}`);
      pickerTrigger.setAttribute('aria-invalid', 'false');
      picker.querySelector('[data-date-error]').hidden = true;
      delete picker.dataset.invalid;
      closeActiveDatePicker(true);
      return;
    }

    if (activePicker && !picker) {
      closeActiveDatePicker();
    }
  });

  document.addEventListener('click', event => {
    if (activePicker && !activePicker.contains(event.target)) {
      closeActiveDatePicker();
    }
  });

  document.addEventListener('keydown', event => {
    if (event.key === 'Escape' && activePicker) {
      closeActiveDatePicker(true);
      return;
    }

    const focusedDay = event.target?.closest?.('[data-calendar-day]');
    const dayOffsets = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -7, ArrowDown: 7 };
    if (!focusedDay || !activePicker || !dayOffsets[event.key]) return;

    const nextDate = new Date(parseDateKeyUtc(focusedDay.dataset.calendarDay).getTime() + dayOffsets[event.key] * MS_PER_DAY);
    const nextDateKey = formatUtcDateKey(nextDate);
    if (activePicker.dataset.minDate && nextDateKey < activePicker.dataset.minDate) return;

    event.preventDefault();
    activePicker.dataset.calendarMonth = nextDateKey.slice(0, 7);
    renderCalendarGrid(activePicker);

    const nextDayButton = activePicker.querySelector(`[data-calendar-day="${nextDateKey}"]`);
    if (nextDayButton && !nextDayButton.disabled) {
      activePicker.querySelectorAll('.calendar-day').forEach(day => { day.tabIndex = -1; });
      nextDayButton.tabIndex = 0;
      nextDayButton.focus();
    }
  });
}
