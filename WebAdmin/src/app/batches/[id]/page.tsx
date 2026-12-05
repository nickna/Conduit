import BatchDetails from '../BatchDetails';

export default async function BatchDetailPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  return <BatchDetails key={id} id={id} />;
}
