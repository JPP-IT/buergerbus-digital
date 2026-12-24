import { SuggestionInput } from '../../../components/SuggestionInput'
import type { Zieladresse } from '../../../types/Zieladresse'
import { suggestTargetAddresses } from '../utils'

type TargetAddressInputProps = {
  label?: string
  labelClassName?: string
  value: string
  onChange: (value: string) => void
  targetAddresses: Zieladresse[]
  placeholder: string
  className: string
}

/** A text field that offers the saved target addresses. Any other address can be typed as well (F03). */
export function TargetAddressInput({ targetAddresses, onChange, ...field }: TargetAddressInputProps) {
  const suggest = (query: string) => suggestTargetAddresses(targetAddresses, query).map((item) => ({ ...item, key: item.id }))

  return (
    <SuggestionInput
      {...field}
      listLabel="Gespeicherte Zieladressen"
      onChange={onChange}
      onChoose={(item) => onChange(item.adresse)}
      suggest={suggest}
      renderItem={(item) => (
        <>
          <span className="block font-semibold text-slate-800">{item.bezeichnung}</span>
          <span className="block text-slate-600">{item.adresse}</span>
        </>
      )}
    />
  )
}
