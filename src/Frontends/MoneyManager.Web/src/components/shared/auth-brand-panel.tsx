/** Painel escuro com a marca, à esquerda das telas de entrada, cadastro e recuperação de senha. */
export function AuthBrandPanel() {
  return (
    <div className="login-panel-left">
      <div className="login-logo">
        <svg width="24" height="24" viewBox="0 0 64 64" fill="none" aria-hidden="true">
          <polyline
            points="10,44 22,28 32,36 44,18 54,26"
            stroke="#0A2B1E"
            strokeWidth="4.5"
            strokeLinecap="round"
            strokeLinejoin="round"
          />
          <circle cx="44" cy="18" r="5" fill="#0A2B1E" />
        </svg>
      </div>
      <h1 className="login-brand">MoneyManager</h1>
      <p className="login-tagline">Controle financeiro inteligente</p>
    </div>
  );
}
