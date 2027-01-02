export default function LogoIcon({ className }) {
  return (
    <svg className={className} viewBox="0 0 48 48" role="img" aria-hidden="true" focusable="false">
      <rect x="6" y="4" width="36" height="40" rx="4" fill="#FFFDF8" stroke="#245443" strokeWidth="2.4"/>
      <line x1="14" y1="4" x2="14" y2="44" stroke="#C58B3A" strokeWidth="2"/>
      <line x1="19" y1="14" x2="36" y2="14" stroke="#245443" strokeWidth="2.4" strokeLinecap="round"/>
      <line x1="19" y1="22" x2="32" y2="22" stroke="#53655D" strokeWidth="2.4" strokeLinecap="round"/>
      <line x1="19" y1="30" x2="35" y2="30" stroke="#53655D" strokeWidth="2.4" strokeLinecap="round"/>
      <polyline points="24,37 27,40 35,33" fill="none" stroke="#C58B3A" strokeWidth="2.6" strokeLinecap="round" strokeLinejoin="round"/>
    </svg>
  );
}
