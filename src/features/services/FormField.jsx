// Một ô nhập có nhãn và lỗi ngay bên dưới. Các props còn lại (type, value, onChange...) chuyển thẳng cho input.
export default function FormField({ label, name, error, multiline = false, ...props }) {
  const Input = multiline ? 'textarea' : 'input';
  return (
    <div className="form-group">
      <label htmlFor={name}>{label}</label>
      <Input
        id={name}
        name={name}
        aria-invalid={Boolean(error)}
        aria-describedby={error ? `${name}-error` : undefined}
        {...props}
      />
      {error && <p id={`${name}-error`} className="api-error">{error}</p>}
    </div>
  );
}
